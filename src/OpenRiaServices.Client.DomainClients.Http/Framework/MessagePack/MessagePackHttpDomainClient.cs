using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipelines;
using System.Net;
using System.Net.Http;
using System.ServiceModel;
using System.Threading;
using System.Threading.Tasks;
using Nerdbank.MessagePack;
using OpenRiaServices.Client.DomainClients.Http;
using PolyType;

namespace OpenRiaServices.Client.DomainClients.MessagePack
{
    /// <summary>
    /// <see cref="DomainClient"/> implementation which uses MessagePack over HTTP.
    /// </summary>
    sealed class MessagePackHttpDomainClient : HttpDomainClient
    {
        internal const string MediaType = "application/vnd.msgpack";
        private static readonly HttpMethod s_queryMethod = new("QUERY");
        private MessagePackSerializer _serializerCache;
        private readonly MessagePackHttpDomainClientFactory _factory;
        private readonly ITypeShapeProvider _typeShapeProvider;

        private MessagePackSerializer Serializer => (_serializerCache ??= _factory.GetSerializer(ServiceInterface, base.EntityTypes, _typeShapeProvider));

        public MessagePackHttpDomainClient(HttpClient httpClient, Type serviceInterface, MessagePackHttpDomainClientFactory factory, ITypeShapeProvider typeShapeProvider)
            : base(httpClient, serviceInterface, factory)
        {
            _factory = factory;
            _typeShapeProvider = typeShapeProvider;
            base.DefaultHttpCompletionOption = HttpCompletionOption.ResponseHeadersRead;
        }

        private protected override Task<HttpResponseMessage> PostAsync(string operationName, IDictionary<string, object> parameters, List<ServiceQueryPart> queryOptions, CancellationToken cancellationToken)
            => SendWithBodyAsync(HttpMethod.Post, operationName, parameters, queryOptions, cancellationToken);

        private protected override Task<HttpResponseMessage> QueryAsync(string operationName, IDictionary<string, object> parameters, List<ServiceQueryPart> queryOptions, CancellationToken cancellationToken)
            => SendWithBodyAsync(s_queryMethod, operationName, parameters, queryOptions, cancellationToken);

        private async Task<HttpResponseMessage> SendWithBodyAsync(HttpMethod method, string operationName, IDictionary<string, object> parameters, List<ServiceQueryPart> queryOptions, CancellationToken cancellationToken)
        {
            using var request = CreateRequestMessage(method, operationName);
            MethodParameters methodParameters = GetMethodParameters(operationName);
            var envelope = CreateRequestEnvelope(operationName, methodParameters, parameters, queryOptions);

            using var stream = new MemoryStream();
            // TODO: If possible, replace this buffering with a custom HttpContent override of SerializeToStream
            // so the request payload can be serialized asynchronously directly to the outgoing request stream.
            var envelopeType = envelope.GetType();
            var envelopeShape = _typeShapeProvider.GetTypeShape(envelopeType) ?? ProtocolTypeShapes.GeneratedTypeShapeProvider.GetTypeShape(envelopeType);
            Serializer.SerializeObject(stream, envelope, envelopeShape, cancellationToken);

            if (!stream.TryGetBuffer(out ArraySegment<byte> buffer))
                buffer = new ArraySegment<byte>(stream.ToArray());

            request.Content = new ByteArrayContent(buffer.Array, buffer.Offset, buffer.Count);
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(MediaType);

            return await HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }

        private static MessagePackRequestEnvelopeBase CreateRequestEnvelope(string operationName, MethodParameters methodParameters, IDictionary<string, object> parameters, List<ServiceQueryPart> queryOptions)
        {
            MessagePackMethodParameters requestParameters = (parameters is { Count: > 0 })
                ? new(methodParameters, parameters) : null;

            if (queryOptions is not null && queryOptions.Count > 0)
            {
                var request = new MessagePackQueryRequestEnvelope()
                {
                    QueryOptions = new List<ServiceQueryPart>(queryOptions.Count),
                    Parameters = requestParameters
                };
                foreach (var queryOption in queryOptions)
                {
                    if (string.Equals(queryOption.QueryOperator, "includeTotalCount", StringComparison.OrdinalIgnoreCase)
                        && bool.TryParse(queryOption.Expression, out bool includeTotalCount))
                    {
                        request.IncludeTotalCount = includeTotalCount;
                    }
                    else
                    {
                        request.QueryOptions.Add(queryOption);
                    }
                }
                return request;
            }

            return string.Equals(operationName, "SubmitChanges", StringComparison.Ordinal)
                ? new MessagePackSubmitRequestEnvelope() { Parameters = requestParameters }
                : new MessagePackInvokeRequestEnvelope() { Parameters = requestParameters };
        }

        private protected override async Task<object> ReadResponseAsync(HttpResponseMessage response, string operationName, Type returnType, CancellationToken cancellationToken)
        {
            using (response)
            {
                if (!response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType != MediaType)
                {
                    var message = string.Format(CultureInfo.InvariantCulture, Resources.DomainClient_UnexpectedHttpStatusCode, (int)response.StatusCode, response.StatusCode);

                    if (response.StatusCode == HttpStatusCode.BadRequest)
                        throw new DomainOperationException(message, OperationErrorStatus.NotSupported, (int)response.StatusCode, null);
                    else if (response.StatusCode == HttpStatusCode.Unauthorized)
                        throw new DomainOperationException(message, OperationErrorStatus.Unauthorized, (int)response.StatusCode, null);
                    else if (response.StatusCode == HttpStatusCode.NotFound)
                        throw new DomainOperationException(message, OperationErrorStatus.NotFound, (int)response.StatusCode, null);
                    else
                        throw new DomainOperationException(message, OperationErrorStatus.ServerError, (int)response.StatusCode, null);
                }

#if NET
                using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
#else
                using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
#endif
                PipeReader pipeReader = PipeReader.Create(stream, _factory.ResponsePipeReaderOptions);

                try
                {
                    switch (await ReadResponseTypeAsync(pipeReader, cancellationToken).ConfigureAwait(false))
                    {
                        case ResponseType.Fault:
                        {
                            DomainServiceFault fault = await Serializer.DeserializeAsync<DomainServiceFault, ProtocolTypeShapes>(pipeReader, cancellationToken)
                                .ConfigureAwait(false);

                            throw new FaultException<DomainServiceFault>(fault,
                                new FaultReason(new[] { new FaultReasonText(fault.ErrorMessage, CultureInfo.CurrentCulture.Name) }),
                                new FaultCode("Sender"),
                                operationName);
                        }
                        case ResponseType.Result when returnType != typeof(void):
                        {
                            var resultShape = _typeShapeProvider.GetTypeShapeOrThrow(returnType);
                            return await Serializer.DeserializeObjectAsync(pipeReader, resultShape, cancellationToken).ConfigureAwait(false);
                        }
                        case ResponseType.Result when returnType == typeof(void):
                        {
                            // Drain result stream to ensure the request is fully read ignore result if any
                            await DrainPipeAsync(pipeReader, cancellationToken).ConfigureAwait(false);
                            return null;
                        }
                        case ResponseType.Empty:
                            return null;
                        default:
                            throw new NotImplementedException();
                    }
                }
                finally
                {
                    await pipeReader.CompleteAsync().ConfigureAwait(false);
                }
            }
        }

        private static async Task DrainPipeAsync(PipeReader pipeReader, CancellationToken cancellationToken)
        {
            while (true)
            {
                ReadResult readResult = await pipeReader.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (readResult.IsCanceled)
                    throw new OperationCanceledException(cancellationToken);
                if (readResult.IsCompleted || readResult.Buffer.Length == 0)
                    break;
                pipeReader.AdvanceTo(readResult.Buffer.End);
            }
        }

        // fixmap(1), followed by the fixstr header and key.
        private static ReadOnlySpan<byte> ResultResponse => [0x81, 0xa6, (byte)'R', (byte)'e', (byte)'s', (byte)'u', (byte)'l', (byte)'t'];
        private static ReadOnlySpan<byte> FaultResponse => [0x81, 0xa5, (byte)'F', (byte)'a', (byte)'u', (byte)'l', (byte)'t'];

        /// <summary>
        /// Read response envelope (v1) which is a map with only a Result or a Fault
        /// </summary>
        /// <param name="pipe"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        /// <exception cref="OperationCanceledException"></exception>
        private static async ValueTask<ResponseType> ReadResponseTypeAsync(PipeReader pipe, CancellationToken cancellationToken)
        {
            int minimumResponseSize = ResultResponse.Length + 1; // A nil result adds one byte.
            ReadResult read = await pipe.ReadAtLeastAsync(minimumResponseSize, cancellationToken).ConfigureAwait(false);
            ReadOnlySequence<byte> buffer = read.Buffer;
            if (read.IsCanceled)
                throw new OperationCanceledException(cancellationToken);

            if (buffer.Length >= minimumResponseSize)
            {
                ReadOnlySpan<byte> firstSpan = buffer.First.Span;
                if (firstSpan.Length < minimumResponseSize)
                {
                    firstSpan = buffer.ToArray();
                }

                if (firstSpan.StartsWith(ResultResponse))
                {
                    pipe.AdvanceTo(buffer.GetPosition(ResultResponse.Length));
                    return ResponseType.Result;
                }

                if (firstSpan.StartsWith(FaultResponse))
                {
                    pipe.AdvanceTo(buffer.GetPosition(FaultResponse.Length));
                    return ResponseType.Fault;
                }
            }
            else if (read.Buffer.Length == 1 && read.Buffer.First.Span[0] == MessagePackCode.MinFixMap)
            {
                // This is a valid response for a method with no result or null.
                pipe.AdvanceTo(buffer.GetPosition(read.Buffer.Length));
                return ResponseType.Empty;
            }

            throw new MessagePackSerializationException("Invalid MessagePack response envelope.");
        }

        private enum ResponseType
        {
            Result,
            Fault,
            Empty,
        }
    }

    [GenerateShapeFor<DomainServiceFault>]
    [GenerateShapeFor<MessagePackQueryRequestEnvelope>]
    [GenerateShapeFor<MessagePackInvokeRequestEnvelope>]
    [GenerateShapeFor<MessagePackSubmitRequestEnvelope>]
    [GenerateShapeFor<IEnumerable<ChangeSetEntry>>]
    partial class ProtocolTypeShapes;
}
