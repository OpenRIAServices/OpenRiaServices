using System;
using System.Diagnostics.CodeAnalysis;
using PolyType;

namespace OpenRiaServices.Client
{
    /// <summary>
    /// Provides a base upon which classes implementing <see cref="IDomainClientFactory"/> should derive.
    /// 
    /// It provides some basic support for specifying the applications base uri using <see cref="ServerBaseUri"/> as 
    /// well as converts http: into https: when <see cref="RequiresSecureEndpoint"/> is enabled.
    /// </summary>
    public abstract class DomainClientFactory : IDomainClientFactory
    {
        private Uri _serverBaseUri;

        /// <summary>
        /// Initializes a new instance of the <see cref="DomainClientFactory"/> class.
        /// </summary>
        public DomainClientFactory()
        {
        }

        /// <summary>
        /// Gets or sets a absolute base URI.
        /// </summary>
        /// <value>
        /// The server base URI.
        /// </value>
        public Uri ServerBaseUri
        {
            get
            {
                return _serverBaseUri;
            }
            set
            {
                ArgumentNullException.ThrowIfNull(value);
                if (!value.IsAbsoluteUri)
                    throw new ArgumentException("ServiceBaseUri must be absolute", nameof(value));

                _serverBaseUri = value;
            }
        }

        /// <summary>
        /// Gets or initializes a value indicating whether HTTP service URIs are upgraded to HTTPS.
        /// The default is <see langword="true"/>.
        /// </summary>
        public bool RequiresSecureEndpoint { get; init; } = true;

        /// <inheritdoc />
        #pragma warning disable CS3003 // PolyType is not CLS compliant
        protected internal virtual ITypeShapeProvider TypeShapeProvider => null!;
        #pragma warning restore CS3003

        /// <summary>
        /// Entry point for creating a new <see cref="DomainClient" /> instance.
        /// 
        /// Arguments are validated and the <paramref name="serviceUri"/> is transformed if necessary based on <see cref="ServerBaseUri"/> and <see cref="RequiresSecureEndpoint"/>.
        /// The actual creation is deferred to the <see cref="CreateDomainClientCore{TService}"/> method.
        /// </summary>
        /// <typeparam name="TService">The service contract interface.</typeparam>
        /// <param name="serviceUri">The service URI (not null).</param>
        /// <exception cref="ArgumentNullException"><paramref name="serviceUri"/> is null.</exception>
        /// <exception cref="InvalidOperationException"><typeparamref name="TService"/> is not an interface.</exception>
        /// <returns>A <see cref="DomainClient"/> to use when communicating with the service</returns>
        public DomainClient CreateDomainClient<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] TService>(Uri serviceUri) where TService : class
        {
            ArgumentNullException.ThrowIfNull(serviceUri);
            if (!typeof(TService).IsInterface)
                throw new InvalidOperationException(Resource.DomainClientFactory_ServiceContractMustBeAnInterface);

            // Compose absolute uri
            if (!serviceUri.IsAbsoluteUri)
            {
                serviceUri = ComposeAbsoluteUri(serviceUri);
            }

            // We want to replace a http scheme (everything before the ':' in a Uri) with https.
            // Doing this via UriBuilder loses the OriginalString. Unfortunately, this leads
            // the builder to include the original port in the output which is not what we want.
            // To stay as close to the original Uri as we can, we'll just do some simple string
            // replacement.
            //
            // Desired output: http://my.domain/mySite.aspx -> https://my.domain/mySite.aspx
            // Builder output: http://my.domain/mySite.aspx -> https://my.domain:80/mySite.aspx
            //   The actual port is probably 443, but including it increases the cross-domain complexity.
            if (RequiresSecureEndpoint && serviceUri.OriginalString.StartsWith("http:", StringComparison.OrdinalIgnoreCase))
            {
                serviceUri = new Uri("https:" + serviceUri.OriginalString.Substring(5 /*("http:").Length*/));
            }

            return CreateDomainClientCore<TService>(serviceUri);
        }

        /// <summary>
        /// Called when the service Uri is relative in order to convert it to an absolute uri,
        ///  this method uses the <see cref="ServerBaseUri"/> source to create an absolute Uri.
        /// </summary>
        protected virtual Uri ComposeAbsoluteUri(Uri serviceUri)
        {
            if (ServerBaseUri == null)
            {
                throw new InvalidOperationException(Resource.DomainClientFactory_UnableToCreateAbsoluteUri);
            }
                

            return new Uri(ServerBaseUri, serviceUri);
        }

        /// <summary>
        /// Creates the actual <see cref="DomainClient" /> instance.
        ///         
        /// This methods is called by the <see cref="DomainClientFactory"/> base class with almost the same arguments as
        /// to <see cref="CreateDomainClient"/> but where the original serviceUri has been processed so that if it was relative
        /// it is now absolute (based on ServerBaseUri) and is the endpoint must be secure then http:// has been changed to https://.
        /// </summary>
        /// <typeparam name="TService">The service contract interface.</typeparam>
        /// <param name="serviceUri">The service URI (not null, exanded based on <see cref="ServerBaseUri"/>).</param>
        /// <returns>A <see cref="DomainClient"/> to use when communicating with the service</returns>
        abstract protected DomainClient CreateDomainClientCore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] TService>(Uri serviceUri) where TService : class;
    }
}
