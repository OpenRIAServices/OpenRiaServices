using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nerdbank.MessagePack;
using OpenRiaServices.Client.DomainClients;
using OpenRiaServices.Client.DomainClients.Http;
using PolyType;
using PolyType.Abstractions;
using PolyType.ReflectionProvider;
using TestDomainServices.NamedUpdates;

namespace OpenRiaServices.Client.Test
{
    [TestClass]
    public partial class HttpDomainClientTests
    {
        [TestMethod]
        public void GeneratedContractProvidesEntityActionParameterShapes()
        {
            var provider = TypeShapeResolver.ResolveDynamicOrThrow<NamedUpdate_CustomValidation.INamedUpdate_CustomValidationContract>().Provider;
            var payload = (IObjectTypeShape)provider.GetTypeShapeOrThrow<MockComplexObject1>();
            var collection = (IEnumerableTypeShape)provider.GetTypeShapeOrThrow<MockComplexObject1[]>();

            Assert.IsNotNull(payload.Constructor);
            Assert.Contains(property => property.HasGetter && property.HasSetter, payload.Properties);
            Assert.AreSame(payload, collection.ElementType);
        }

        [TestMethod]
        [DataRow("http://localhost/TestService", "https://localhost/TestService/")]
        [DataRow("HTTP://localhost:5000/TestService", "https://localhost:5000/TestService/")]
        [DataRow("https://localhost/TestService", "https://localhost/TestService/")]
        [DataRow("TestService", "https://localhost/root/TestService/")]
        public void FactoryUsesSecureEndpointsByDefault(string serviceUri, string expectedUri)
        {
            using var httpClient = new HttpClient();
            IDomainClientFactory factory = new BinaryHttpDomainClientFactory(new Uri("http://localhost/root/"), _ => httpClient);

            var client = factory.CreateDomainClient<ITestServiceContract>(new Uri(serviceUri, UriKind.RelativeOrAbsolute));

            Assert.IsNotNull(client);
            Assert.AreEqual(new Uri(expectedUri), httpClient.BaseAddress);
        }

        [TestMethod]
        [DataRow(DomainClientType.Binary)]
        [DataRow(DomainClientType.Xml)]
        [DataRow(DomainClientType.MessagePack)]
        public void FactoryCanOptOutOfSecureEndpoints(DomainClientType clientType)
        {
            using var httpClient = new HttpClient();
            var baseUri = new Uri("http://localhost/root/");
            IDomainClientFactory factory = clientType switch
            {
                DomainClientType.Binary => new BinaryHttpDomainClientFactory(baseUri, _ => httpClient) { RequiresSecureEndpoint = false },
                DomainClientType.Xml => new XmlHttpDomainClientFactory(baseUri, _ => httpClient) { RequiresSecureEndpoint = false },
                DomainClientType.MessagePack => new MessagePackHttpDomainClientFactory(baseUri, _ => httpClient) { RequiresSecureEndpoint = false },
                _ => throw new ArgumentOutOfRangeException(nameof(clientType))
            };

            var client = factory.CreateDomainClient<ITestServiceContract>(new Uri("TestService", UriKind.Relative));

            Assert.IsNotNull(client);
            Assert.AreEqual(new Uri("http://localhost/root/TestService/"), httpClient.BaseAddress);
        }

        [TestMethod]
        public void FactoryValidatesContractAndServiceUri()
        {
            var factory = new BinaryHttpDomainClientFactory(new Uri("https://localhost/"), _ => throw new AssertFailedException("HTTP client creation was not expected."));

            Assert.Throws<ArgumentNullException>(() => factory.CreateDomainClient<ITestServiceContract>(null));
            Assert.Throws<ArgumentException>(() => factory.CreateDomainClient<string>(new Uri("TestService", UriKind.Relative)));
        }

        [TestMethod]
        [DataRow(DomainClientType.Binary, false)]
        [DataRow(DomainClientType.Binary, true)]
        [DataRow(DomainClientType.Xml, false)]
        [DataRow(DomainClientType.Xml, true)]
        [DataRow(DomainClientType.MessagePack, false)]
        [DataRow(DomainClientType.MessagePack, true)]
        public async Task RequestsUseHttpClientVersionSettings(DomainClientType clientType, bool useQuery)
        {
            using var handler = new RequestCheckingHandler(useQuery ? new HttpMethod("QUERY") : HttpMethod.Post);
            using var httpClient = new HttpClient(handler)
            {
                DefaultRequestVersion = HttpVersion.Version20,
                DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher
            };

            var serviceUri = new Uri("https://localhost/TestService/");
            HttpDomainClientFactory factory = clientType switch
            {
                DomainClientType.Binary => new BinaryHttpDomainClientFactory(serviceUri, _ => httpClient),
                DomainClientType.Xml => new XmlHttpDomainClientFactory(serviceUri, _ => httpClient),
                DomainClientType.MessagePack => new MessagePackHttpDomainClientFactory(serviceUri, _ => httpClient),
                _ => throw new ArgumentOutOfRangeException(nameof(clientType))
            };
            factory.UseQueryHttpMethod = useQuery;
            factory.MaxQueryStringLength = 0;

            var domainClient = factory.CreateDomainClient<ISynchronousServiceContract>(serviceUri);
            domainClient.EntityTypes = Array.Empty<Type>();
            var args = new InvokeArgs("Echo", typeof(string),
                new Dictionary<string, object> { { "value", "test" } }, hasSideEffects: !useQuery);

            await Assert.ThrowsAsync<DomainOperationException>(() => domainClient.InvokeAsync(args, CancellationToken.None));
            Assert.AreEqual(1, handler.RequestCount);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task MessagePackSelectsTypeShapeProviderPerContract(bool useExplicitReflection)
        {
            var bytes = new ArrayBufferWriter<byte>();
            var writer = new MessagePackWriter(bytes);
            writer.WriteMapHeader(1);
            writer.Write("Result");
            writer.WriteMapHeader(1);
            writer.Write(nameof(ShapeTestResult.Value));
            writer.Write("echoed");
            writer.Flush();

            var reflection = ReflectionTypeShapeProvider.Default;
            var generated = TypeShapeResolver.ResolveDynamicOrThrow<IGeneratedShapeContract>().Provider;
            var converterFactory = new PayloadShapeTracker();
            var serializer = new MessagePackSerializer { ConverterFactories = [converterFactory] };
            using var handler = new MessagePackResponseHandler(bytes.WrittenMemory, HttpStatusCode.OK);
            using var generatedHttpClient = new HttpClient(handler, disposeHandler: false);
            using var unshapedHttpClient = new HttpClient(handler, disposeHandler: false);
            var baseUri = new Uri("https://localhost/");
            var generatedUri = new Uri(baseUri, "Generated/");
            var unshapedUri = new Uri(baseUri, "Unshaped/");
            HttpClient CreateHttpClient(Uri uri) => uri == generatedUri ? generatedHttpClient : unshapedHttpClient;
            var factory = useExplicitReflection
                ? new MessagePackHttpDomainClientFactory(baseUri, CreateHttpClient, reflection, serializer)
                : new MessagePackHttpDomainClientFactory(baseUri, CreateHttpClient, serializer);

            var generatedClient = factory.CreateDomainClient<IGeneratedShapeContract>(generatedUri);
            var unshapedClient = factory.CreateDomainClient<IUnshapedContract>(unshapedUri);

            foreach (var (client, expectedProvider) in new[]
            {
                (generatedClient, useExplicitReflection ? reflection : generated),
                (unshapedClient, reflection),
            })
            {
                converterFactory.RequestProvider = converterFactory.ResponseProvider = null;
                client.EntityTypes = Array.Empty<Type>();
                var args = new InvokeArgs("Echo", typeof(ShapeTestResult),
                    new Dictionary<string, object> { { "value", new ShapeTestParameter { Value = "test" } } }, hasSideEffects: true);

                var result = await client.InvokeAsync(args, CancellationToken.None);

                Assert.AreEqual("echoed", ((ShapeTestResult)result.ReturnValue).Value);
                Assert.AreSame(expectedProvider, converterFactory.RequestProvider);
                Assert.AreSame(expectedProvider, converterFactory.ResponseProvider);
            }
        }

        private sealed class PayloadShapeTracker : IMessagePackConverterFactory
        {
            public ITypeShapeProvider RequestProvider { get; set; }
            public ITypeShapeProvider ResponseProvider { get; set; }

            public MessagePackConverter CreateConverter(Type type, ITypeShape shape, in ConverterContext context)
            {
                if (type == typeof(ShapeTestParameter))
                    RequestProvider = shape.Provider;
                if (type == typeof(ShapeTestResult))
                    ResponseProvider = shape.Provider;
                return null;
            }
        }

        [GenerateShape(IncludeMethods = MethodShapeFlags.AllPublic)]
        public partial interface IGeneratedShapeContract
        {
            ShapeTestResult Echo(ShapeTestParameter value);
        }

        public interface IUnshapedContract
        {
            ShapeTestResult Echo(ShapeTestParameter value);
        }

        public sealed class ShapeTestParameter
        {
            public string Value { get; set; }
        }

        public sealed class ShapeTestResult
        {
            public string Value { get; set; }
        }

        [TestMethod]
        [DataRow("echoed")]
        [DataRow(null)]
        public async Task MessagePackReadsV1Result(string expected)
        {
            var bytes = new ArrayBufferWriter<byte>();
            var writer = new MessagePackWriter(bytes);
            writer.WriteMapHeader(1);
            writer.Write("Result");
            writer.Write(expected);
            writer.Flush();

            var result = await InvokeWithMessagePackResponseAsync(bytes.WrittenMemory, typeof(string), HttpStatusCode.OK);

            Assert.AreEqual(expected, result.ReturnValue);
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public async Task MessagePackReadsVoidResult(bool omitResult)
        {
            var bytes = new ArrayBufferWriter<byte>();
            var writer = new MessagePackWriter(bytes);
            writer.WriteMapHeader(omitResult ? 0 : 1);
            if (!omitResult)
            {
                writer.Write("Result");
                writer.WriteNil();
            }
            writer.Flush();

            var result = await InvokeWithMessagePackResponseAsync(bytes.WrittenMemory, typeof(void), HttpStatusCode.OK);

            Assert.IsNull(result.ReturnValue);
        }


        [TestMethod]
        public async Task MessagePackReadsFragmentedFaultOnHttpError()
        {
            var bytes = new ArrayBufferWriter<byte>();
            var writer = new MessagePackWriter(bytes);
            writer.WriteMapHeader(1);
            writer.Write("Fault");
            writer.WriteMapHeader(2);
            writer.Write("ErrorCode");
            writer.Write(403);
            writer.Write("ErrorMessage");
            writer.Write("Access denied by the service.");
            writer.Flush();

            var error = await Assert.ThrowsAsync<DomainOperationException>(
                () => InvokeWithMessagePackResponseAsync(bytes.WrittenMemory, typeof(string), HttpStatusCode.Forbidden));

            Assert.AreEqual(OperationErrorStatus.Unauthorized, error.Status);
            Assert.AreEqual(403, error.ErrorCode);
            Assert.AreEqual("Access denied by the service.", error.Message);
        }

        private static async Task<InvokeCompletedResult> InvokeWithMessagePackResponseAsync(ReadOnlyMemory<byte> body, Type returnType, HttpStatusCode status)
        {
            using var handler = new MessagePackResponseHandler(body, status);
            using var httpClient = new HttpClient(handler);
            var serviceUri = new Uri("https://localhost/TestService/");
            var factory = new MessagePackHttpDomainClientFactory(serviceUri, _ => httpClient,
                typeShapeProvider: MessagePackResponseTestShapes.GeneratedTypeShapeProvider);
            var client = factory.CreateDomainClient<ITestServiceContract>(serviceUri);
            client.EntityTypes = Array.Empty<Type>();
            return await client.InvokeAsync(new InvokeArgs("Echo", returnType, new Dictionary<string, object>(), hasSideEffects: false), CancellationToken.None);
        }

        private sealed class MessagePackResponseHandler(ReadOnlyMemory<byte> body, HttpStatusCode status) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var content = new StreamContent(new FragmentedStream(body.ToArray()));
                content.Headers.ContentType = new("application/vnd.msgpack");
                return Task.FromResult(new HttpResponseMessage(status) { Content = content });
            }
        }

        private sealed class FragmentedStream(byte[] bytes) : MemoryStream(bytes)
        {
            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
                => base.ReadAsync(buffer[..Math.Min(buffer.Length, 1)], cancellationToken);
        }

        public enum DomainClientType
        {
            Binary,
            Xml,
            MessagePack
        }

        public interface ITestServiceContract
        {
            Task<string> Echo(string value);
            Task WithParameters(string callback, int asyncState);
            Task NoParameters();
        }

        public interface ILegacyServiceContract
        {
            IAsyncResult BeginEcho(string value, AsyncCallback callback, object asyncState);
            string EndEcho(IAsyncResult result);
        }

        public interface ISynchronousServiceContract
        {
            string Echo(string value);
            void WithParameters(string callback, int asyncState);
            void NoParameters();
        }

        [TestMethod]
        [DataRow(typeof(ITestServiceContract))]
        [DataRow(typeof(ISynchronousServiceContract))]
        public void MethodParametersSupportsSynchronousTaskAndLegacyContracts(Type serviceContract)
        {
            var parameters = new MethodParameters(serviceContract, "WithParameters");
            Assert.AreEqual(typeof(string), parameters.GetTypeForMethodParameter("callback"));
            Assert.AreEqual(typeof(int), parameters.GetTypeForMethodParameter("asyncState"));
            var emptyParameters = new MethodParameters(serviceContract, "NoParameters");
            Assert.Throws<MissingMethodException>(() => emptyParameters.GetTypeForMethodParameter("callback"));

            var legacyParameters = new MethodParameters(typeof(ILegacyServiceContract), "Echo");
            Assert.AreEqual(typeof(string), legacyParameters.GetTypeForMethodParameter("value"));
            Assert.Throws<MissingMethodException>(() => legacyParameters.GetTypeForMethodParameter("callback"));
            Assert.Throws<MissingMethodException>(() => new MethodParameters(typeof(ITestServiceContract), "Missing"));
        }

        private sealed class RequestCheckingHandler(HttpMethod method) : HttpMessageHandler
        {
            public int RequestCount { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                RequestCount++;
                Assert.AreEqual(method, request.Method);
                Assert.AreEqual(HttpVersion.Version20, request.Version);
                Assert.AreEqual(HttpVersionPolicy.RequestVersionOrHigher, request.VersionPolicy);
                Assert.IsNotNull(request.Content);

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("Test response without a serialized service result.")
                });
            }
        }

        [GenerateShapeFor<string>]
        partial class MessagePackResponseTestShapes;
    }
}
