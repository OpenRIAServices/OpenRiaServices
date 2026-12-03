using Nerdbank.MessagePack;
using OpenRiaServices.Client.DomainClients.MessagePack;
using OpenRiaServices.Client.DomainClients.MessagePack.Converters;
using PolyType;
using PolyType.Abstractions;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO.Pipelines;
using System.Linq;
using System.Net.Http;
using System.Reflection;

#nullable enable

namespace OpenRiaServices.Client.DomainClients
{
    /// <summary>
    /// A <see cref="DomainClientFactory"/> that communicates with the server using MessagePack over HTTP.
    /// </summary>
    public class MessagePackHttpDomainClientFactory : HttpDomainClientFactory
    {
        private readonly ConcurrentDictionary<Type, MessagePackSerializer> _serializerCache = new ConcurrentDictionary<Type, MessagePackSerializer>();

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
        /// <param name="typeShapeProvider">Type shape provider</param>
        /// <param name="serializer">Serializer settings used for serialization. If <see langword="null" />, a default serializer will be created.</param>
        public MessagePackHttpDomainClientFactory(Uri serverBaseUri, Func<Uri, HttpClient> httpClientFactory, ITypeShapeProvider typeShapeProvider, MessagePackSerializer? serializer = null)
            : base(serverBaseUri, httpClientFactory)
        {
            ArgumentNullException.ThrowIfNull(typeShapeProvider);
            TypeShapeProvider = typeShapeProvider;

            Internal.MetaType.TypeShapeProvider ??= typeShapeProvider;

            BaseSerializerSerializer = MessagePackUtility.ConfigureSerializer(serializer ?? new MessagePackSerializer(),
                [new MessagePackMethodParametersConverter(TypeShapeProvider), new ChangeSetEntryConverter(TypeShapeProvider)]);
        }

        /// <summary>
        /// Creates a new instance of the <see cref="MessagePackHttpDomainClientFactory"/> class.
        /// </summary>
        /// <param name="serverBaseUri">The value base all service Uris on (see <see cref="DomainClientFactory.ServerBaseUri"/>)</param>
        /// <param name="httpClientFactory">method creating a new HttpClient given the <see cref="Uri"/> of the server endpoint, should never return <see langword="null" /></param>
        /// <param name="serializer">Serializer settings used for serialization. If <see langword="null" />, a default serializer will be created.</param>
        public MessagePackHttpDomainClientFactory(Uri serverBaseUri, Func<Uri, HttpClient> httpClientFactory, MessagePackSerializer? serializer = null)
            : this(serverBaseUri, httpClientFactory, PolyType.ReflectionProvider.ReflectionTypeShapeProvider.Default, serializer)
        {
        }

        /// <inheritdoc />
        protected override DomainClient CreateDomainClientCore(Type serviceContract, Uri serviceUri, bool requiresSecureEndpoint)
        {
            HttpClient httpClient = CreateHttpClient(serviceUri, MessagePackHttpDomainClient.MediaType);
            return new MessagePackHttpDomainClient(httpClient, serviceContract, this);
        }

        internal MessagePackSerializer BaseSerializerSerializer { get; }
        internal ITypeShapeProvider TypeShapeProvider { get; }

        internal MessagePackSerializer GetSerializer(Type service, IEnumerable<Type> knownTypes)
        {
            return _serializerCache.GetOrAdd(service, static (_, args) =>
            {
                // Create a final serializer which use ObjectConverterFactory to do custom union converter
                // while delegating actual serialization to objectSerialiser
                var converterFactory = new ObjectConverterFactory(args.knownTypes, args.Item1.TypeShapeProvider, args.Item1.BaseSerializerSerializer);
                return args.Item1.BaseSerializerSerializer with
                {
                    DerivedTypeUnions = [.. converterFactory.GetDerivedTypeUnions(), .. args.Item1.BaseSerializerSerializer.DerivedTypeUnions],
                    ConverterFactories = [converterFactory, .. args.Item1.BaseSerializerSerializer.ConverterFactories],
                };
            }, (this, knownTypes));
        }

    }
}
