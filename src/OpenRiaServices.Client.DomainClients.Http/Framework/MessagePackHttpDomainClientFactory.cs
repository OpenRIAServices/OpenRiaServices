using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO.Pipelines;
using System.Net.Http;
using System.Runtime.CompilerServices;
using Nerdbank.MessagePack;
using OpenRiaServices.Client.DomainClients.MessagePack;
using OpenRiaServices.Client.DomainClients.MessagePack.Converters;
using PolyType;
using PolyType.Abstractions;
using PolyType.ReflectionProvider;

#nullable enable

namespace OpenRiaServices.Client.DomainClients
{
    /// <summary>
    /// A <see cref="DomainClientFactory"/> that communicates with the server using MessagePack over HTTP.
    /// </summary>
    public sealed class MessagePackHttpDomainClientFactory : HttpDomainClientFactory
    {
        private readonly ConcurrentDictionary<Type, MessagePackSerializer> _serializerCache = new ConcurrentDictionary<Type, MessagePackSerializer>();
        // Cache serialisers one per type shape provider (most apps will only have one)
        // since some converters (e.g. MessagePackMethodParametersConverter) need to know the type shape provider to resolve types.
        // Caching ensures the same converter instances are used for all service contracts with the same type shape provider.
        private readonly ConditionalWeakTable<ITypeShapeProvider, MessagePackSerializer> _baseSerializerCache = new();
        private readonly MessagePackSerializer _serializer;
        private readonly ITypeShapeProvider? _explicitTypeShapeProvider;
        private readonly ITypeShapeProvider _typeShapeProvider;

        /// <inheritdoc />
        /// <remarks>
        /// This is the provider specified in the constructor, or <see cref="ReflectionTypeShapeProvider"/> if no provider was specified.
        /// </remarks>
        public override ITypeShapeProvider TypeShapeProvider => _typeShapeProvider;

        /// <summary>
        /// Gets or sets the options used when creating the response <see cref="PipeReader" /> used for reading MessagePack responses.
        /// The default buffer size is increased to 256 KB
        /// </summary>
        /// <remarks>Ensure at least 64 KB is used to avoid very slow request parsing.</remarks>
        public StreamPipeReaderOptions ResponsePipeReaderOptions
        {
            get;
            init => field = value ?? throw new ArgumentNullException(nameof(value));
        } = new StreamPipeReaderOptions(bufferSize: 256 * 1024, leaveOpen: true);

        /// <summary>
        /// Creates a new instance of the <see cref="MessagePackHttpDomainClientFactory"/> class.
        /// </summary>
        /// <param name="serverBaseUri">The value base all service Uris on (see <see cref="DomainClientFactory.ServerBaseUri"/>)</param>
        /// <param name="httpClientFactory">method creating a new HttpClient given the <see cref="Uri"/> of the server endpoint, should never return <see langword="null" /></param>
        /// <param name="typeShapeProvider">The type shape provider to use for all service contracts, without automatic discovery.</param>
        /// <param name="serializer">Serializer settings used for serialization. If <see langword="null" />, a default serializer will be created.</param>
        public MessagePackHttpDomainClientFactory(Uri serverBaseUri, Func<Uri, HttpClient> httpClientFactory, ITypeShapeProvider typeShapeProvider, MessagePackSerializer? serializer = null)
            : this(serverBaseUri, serializer, httpClientFactory, typeShapeProvider ?? throw new ArgumentNullException(nameof(typeShapeProvider)))
        {
            _explicitTypeShapeProvider = typeShapeProvider;
        }

        /// <summary>
        /// Creates a new instance of the <see cref="MessagePackHttpDomainClientFactory"/> class.
        /// </summary>
        /// <param name="serverBaseUri">The value base all service Uris on (see <see cref="DomainClientFactory.ServerBaseUri"/>)</param>
        /// <param name="httpClientFactory">method creating a new HttpClient given the <see cref="Uri"/> of the server endpoint, should never return <see langword="null" /></param>
        /// <param name="serializer">Serializer settings used for serialization. If <see langword="null" />, a default serializer will be created.</param>
        /// <remarks>Generated shapes are preferred for each service contract. The default reflection provider handles types without generated shapes.</remarks>
#if NET
        [RequiresUnreferencedCode("Use constructor with explicit TypeShapeProvider. This use PolyType Reflection provider which requires unreferenced code.")]
        [RequiresDynamicCode("Use constructor with explicit TypeShapeProvider. This use PolyType Reflection provider which requires dynamic code.")]
#endif
        public MessagePackHttpDomainClientFactory(Uri serverBaseUri, Func<Uri, HttpClient> httpClientFactory, MessagePackSerializer? serializer = null)
            // Keep the reflection provider off the explicit constructor's call path so it can be trimmed.
            : this(serverBaseUri, serializer, httpClientFactory, ReflectionTypeShapeProvider.Default)
        {
        }

        private MessagePackHttpDomainClientFactory(Uri serverBaseUri, MessagePackSerializer? serializer, Func<Uri, HttpClient> httpClientFactory, ITypeShapeProvider typeShapeProvider)
            : base(serverBaseUri, httpClientFactory)
        {
            _typeShapeProvider = typeShapeProvider;
            _serializer = serializer ?? new MessagePackSerializer();
        }

        /// <inheritdoc />
        protected override DomainClient CreateDomainClientCore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] TService>(Uri serviceUri)
            where TService : class
        {
            HttpClient httpClient = CreateHttpClient(serviceUri, MessagePackHttpDomainClient.MediaType);
            var typeShapeProvider = _explicitTypeShapeProvider ?? ResolveTypeShapeProvider<TService>();
            return new MessagePackHttpDomainClient(httpClient, typeof(TService), this, typeShapeProvider);
        }

        private ITypeShapeProvider ResolveTypeShapeProvider<TService>()
            => TypeShapeResolver.ResolveDynamic<TService>()?.Provider ?? TypeShapeProvider;

        private MessagePackSerializer CreateBaseSerializer(ITypeShapeProvider provider)
            => MessagePackUtility.ConfigureSerializer(_serializer,
                [new MessagePackMethodParametersConverter(provider), new ChangeSetEntryConverter(provider)]);

        /// <summary>Gets the serializer with the service contract's known entity types.</summary>
        internal MessagePackSerializer GetSerializer(Type service, IEnumerable<Type> knownTypes, ITypeShapeProvider typeShapeProvider)
        {
            return _serializerCache.GetOrAdd(service, static (_, args) =>
            {
                var baseSerializer = args.Factory._baseSerializerCache.GetValue(args.typeShapeProvider, args.Factory.CreateBaseSerializer);
                // Create a final serializer which use ObjectConverterFactory to do custom union converter
                // while delegating actual serialization to objectSerialiser
                var converterFactory = new ObjectConverterFactory(args.knownTypes, args.typeShapeProvider, baseSerializer);
                return baseSerializer with
                {
                    DerivedTypeUnions = [.. converterFactory.GetDerivedTypeUnions(), .. baseSerializer.DerivedTypeUnions],
                    ConverterFactories = [converterFactory, .. baseSerializer.ConverterFactories],
                };
            }, (Factory: this, knownTypes, typeShapeProvider));
        }

    }
}
