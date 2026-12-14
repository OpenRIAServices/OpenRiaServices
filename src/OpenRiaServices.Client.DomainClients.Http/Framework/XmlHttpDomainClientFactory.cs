using System;
using PolyType;
using PolyType.ReflectionProvider;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Xml;
using OpenRiaServices.Client.DomainClients.Http;

namespace OpenRiaServices.Client.DomainClients
{
    /// <summary>
    ///  A <see cref="DomainClientFactory"/> which uses <see cref="System.Runtime.Serialization.DataContractSerializer"/> to 
    ///  communicates with the server by sending plain (text based) Xml over <see cref="HttpClient"/> using <c>application/xml</c> media type.
    /// </summary>
#if NET
    [RequiresDynamicCode("Use MessagePackHttpDomainClient instead. Data Contract Serialization and Deserialization might require types that cannot be statically analyzed.")]
    [RequiresUnreferencedCode("Use MessagePackHttpDomainClient instead. Data Contract Serialization and Deserialization might require types that cannot be statically analyzed. Make sure all of the required types are preserved.")]
#endif
    public class XmlHttpDomainClientFactory : HttpDomainClientFactory
    {
        /// <summary>
        /// Gets or sets the quotas used by <see cref="XmlDictionaryReader"/> when reading responses.
        /// </summary>
        public XmlDictionaryReaderQuotas ReaderQuotas { get; set; } = CreateMaxQuotas();

        /// <inheritdoc />
        public XmlHttpDomainClientFactory(Uri serverBaseUri, HttpMessageHandler messageHandler) : base(serverBaseUri, messageHandler)
        {
        }

        /// <inheritdoc />
        public XmlHttpDomainClientFactory(Uri serverBaseUri, Func<Uri, HttpClient> httpClientFactory) : base(serverBaseUri, httpClientFactory)
        {
        }

        /// <inheritdoc />
        /// <remarks>Data contract serialization uses reflection, so this is always <see cref="ReflectionTypeShapeProvider"/>.</remarks>
        public override ITypeShapeProvider TypeShapeProvider => ReflectionTypeShapeProvider.Default;

        /// <inheritdoc />
        protected override DomainClient CreateDomainClientCore<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] TService>(Uri serviceUri)
        {
            HttpClient httpClient = CreateHttpClient(serviceUri, XmlHttpDomainClient.MediaType);

            return new XmlHttpDomainClient(httpClient, typeof(TService), this);
        }

        private static XmlDictionaryReaderQuotas CreateMaxQuotas()
        {
            var quotas = new XmlDictionaryReaderQuotas();
            XmlDictionaryReaderQuotas.Max.CopyTo(quotas);
            return quotas;
        }
    }
}
