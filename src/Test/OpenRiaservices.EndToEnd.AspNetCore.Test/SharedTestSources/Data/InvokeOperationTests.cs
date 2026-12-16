extern alias SSmDsClient;
using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Cities;
using Microsoft.Silverlight.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenRiaServices.Client;
using OpenRiaServices.Silverlight.Testing;
using TestDomainServices;

namespace OpenRiaServices.Client.Test
{
    using Resource = SSmDsClient::OpenRiaServices.Client.Resource;
    using TypeUtility = SSmDsClient::OpenRiaServices.TypeUtility;

    [TestClass]
    public class InvokeOperationTests : UnitTestBase
    {
        [TestMethod]
        [WorkItem(196039)]
        public async Task InvokeOperation_RoundtripDouble()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            const double value = 9.2233720368547758E+18;

            var result = await context.RoundtripDoubleAsync(value, TestContext.CancellationToken);

            Assert.AreEqual(value, result.Value);
        }

        [TestMethod]
        public void ClientValidation_InvokeOperation()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            ExceptionHelper.ExpectValidationException(
                () => context.InvokeOperationWithParamValidationAsync(-3, "ABC", new CityWithCacheData(), TestContext.CancellationToken),
                "The field a must be between 0 and 10.",
                typeof(RangeAttribute),
                -3);
        }

        [TestMethod]
        public async Task ServerValidation_InvokeOperation()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            var exception = await ExceptionHelper.ExpectExceptionAsync<DomainOperationException>(
                () => context.InvokeOperationWithParamValidationAsync(5, "ex", new CityWithCacheData(), TestContext.CancellationToken),
                string.Format(Resource.DomainContext_InvokeOperationFailed_Validation, "InvokeOperationWithParamValidation"));

            Assert.AreEqual(OperationErrorStatus.ValidationFailed, exception.Status);
            Assert.HasCount(1, exception.ValidationErrors);
            Assert.AreEqual("Server validation exception thrown!", exception.ValidationErrors.Single().ErrorMessage);
        }

        [TestMethod]
        public async Task InvokeOperation_Cancellation()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            using var cancellation = new CancellationTokenSource();
            Task<InvokeResult<string>> invokeTask = context.ReturnsString_OnlineAsync("Ruby", cancellation.Token);
            cancellation.Cancel();

            await ExceptionHelper.ExpectExceptionAsync<TaskCanceledException>(() => invokeTask);
        }

        [TestMethod]
        public async Task InvokeOperation_Basic()
        {
            var context = new CityDomainContext(TestURIs.Cities);

            var result = await context.EchoAsync("hello", TestContext.CancellationToken);

            Assert.AreEqual("Echo: hello", result.Value);
        }

        [TestMethod]
        public async Task InvokeOperation_VoidInputAndOutput()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            await context.VoidInvokeNoSideEffectsAndNoCachingAsync(TestContext.CancellationToken);
        }

        [TestMethod]
        [FullTrustTest]
        public async Task InvokeOperation_ReturnsXElement()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            var expected = XElement.Parse("<Foo xmlns=\"foo\">Bar</Foo>");

            var result = await context.ReturnsXElementAsync(expected, TestContext.CancellationToken);

            Assert.AreEqual(expected.ToString(), result.Value.ToString());
        }

        [TestMethod]
        public async Task InvokeOperation_ReturnsEntity()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            var result = await context.ReturnsEntity_OnlineAsync(new MixedType(), "MixedType_Other", TestContext.CancellationToken);

            Assert.AreEqual("MixedType_Other", result.Value.ID);
        }

        [TestMethod]
        public async Task InvokeOperation_ReturnsEntityCollection()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            var result = await context.ReturnsEntityCollection_OnlineAsync(3, TestContext.CancellationToken);

            Assert.HasCount(3, result.Value);
        }

        [TestMethod]
        public async Task InvokeOperation_ReturnsIDictionary()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            var expected = new Dictionary<string, int> { ["1"] = 1, ["2"] = 2, ["3"] = 3 };

            var result = await context.ReturnsDictionaryAsync(expected, TestContext.CancellationToken);

            Assert.HasCount(expected.Count, result.Value);
            foreach (var item in expected)
            {
                Assert.AreEqual(item.Value, result.Value[item.Key]);
            }
        }

        [TestMethod]
        public async Task InvokeOperation_VariousParameterTypes()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            var result = await context.VariousParameterTypesAsync("hello", 2, true, TestContext.CancellationToken);

            Assert.AreEqual(8, result.Value);
        }

        [TestMethod]
        public void InvokeOperation_VariousParameterTypes_WithInvalidParameter()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            var exception = Assert.ThrowsExactly<ValidationException>(
                () => context.VariousParameterTypesAsync(null, 2, true, TestContext.CancellationToken));

            Assert.AreEqual(typeof(RequiredAttribute), exception.ValidationAttribute.GetType());
            Assert.AreEqual("The str field is required.", exception.Message);
        }

        [TestMethod]
        public async Task InvokeOperation_Exceptions()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            var exception = await ExceptionHelper.ExpectExceptionAsync<DomainOperationException>(
                () => context.ThrowOnlineExceptionAsync(TestContext.CancellationToken),
                string.Format(Resource.DomainContext_InvokeOperationFailed, "ThrowOnlineException", "Invalid operation."));

            Assert.AreEqual(OperationErrorStatus.NotSupported, exception.Status);
            Assert.AreEqual(400, exception.ErrorCode);
        }

        [TestMethod]
        public async Task InvokeOperation_AuthenticationTest()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            var exception = await ExceptionHelper.ExpectExceptionAsync<DomainOperationException>(
                () => context.MethodRequiresAuthenticationAsync(TestContext.CancellationToken),
                string.Format(Resource.DomainContext_InvokeOperationFailed, "MethodRequiresAuthentication", "Access to operation 'MethodRequiresAuthentication' was denied."));

            Assert.AreEqual(OperationErrorStatus.Unauthorized, exception.Status);
            Assert.AreEqual(401, exception.ErrorCode);
        }

        [TestMethod]
        public async Task InvokeOperation_EntityParameter()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            var entity = new A { BID1 = 1, RequiredString = "Foo" };

            var result = await context.IncrementBid1ForAAsync(entity, TestContext.CancellationToken);

            Assert.AreEqual(entity.BID1 + 1, result.Value);
        }

        [TestMethod]
        public void InvokeOperation_EntityParameter_Invalid()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            var entity = new A { BID1 = 1 };

            var exception = Assert.ThrowsExactly<ValidationException>(() => context.IncrementBid1ForAByAsync(entity, 4, TestContext.CancellationToken));

            Assert.AreEqual(typeof(RangeAttribute), exception.ValidationAttribute.GetType());
            Assert.AreEqual(4, exception.Value);
            Assert.AreEqual("The field delta must be between 5 and 10.", exception.Message);
        }

        [TestMethod]
        [WorkItem(211819)]
        [Description("Checks that Invoke Operations with IEnumerable of Entities as parameters work properly.")]
        public async Task InvokeOperation_IEnumerableParameters()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            TestEntityForInvokeOperations[] entities = CreateInvokeEntities();

            var result = await context.InvokeOpWithIEnumerableParamAsync(entities.AsEnumerable(), TestContext.CancellationToken);

            AssertEntitiesEqual(entities, result.Value);
        }

        [TestMethod]
        [Description("Checks that Invoke Operations with IEnumerable of non-serializable types such as LINQ enumerables work.")]
        public async Task InvokeOperation_IEnumerableParameters_LinqSelect()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            var entities = Enumerable.Range(1, 3)
                .Select(i => new TestEntityForInvokeOperations { Key = i, StrProp = "Str" + i, CTProp = new TestCT { CTProp1 = i, CTProp2 = "CtStr1" } });

            var result = await context.InvokeOpWithIEnumerableParamAsync(entities, TestContext.CancellationToken);

            AssertEntitiesEqual(entities.ToArray(), result.Value);
        }

        [TestMethod]
        [WorkItem(211819)]
        [Description("Checks that Invoke Operations with IEnumerable of Entities as parameters and no side effects work properly.")]
        public async Task InvokeOperationWithNoSideEffects_IEnumerableParameters()
        {
            var context = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            TestEntityForInvokeOperations[] entities = CreateInvokeEntities();

            var result = await context.InvokeOpWithIEnumerableParamAndNoSideEffectsAsync(entities.AsEnumerable(), TestContext.CancellationToken);

            AssertEntitiesEqual(entities, result.Value);
        }

        [TestMethod]
        [FullTrustTest]
        [Description("Verify invoke operation parameters using supported primitive types")]
        public async Task InvokeOperationParams_TestPrimitive()
        {
            var provider = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            await provider.LoadAsync(provider.GetMixedTypesQuery(), TestContext.CancellationToken);
            var changed = provider.MixedTypes.Single(t => t.ID == "MixedType_Max");
            var values = provider.MixedTypes.Single(t => t.ID == "MixedType_Other");

            var result = await provider.TestPrimitive_OnlineAsync(
                changed, values.BooleanProp, values.ByteProp, values.SByteProp, values.Int16Prop, values.UInt16Prop,
                values.Int32Prop, values.UInt32Prop, values.Int64Prop, values.UInt64Prop, values.CharProp, values.DoubleProp,
                values.SingleProp, TestContext.CancellationToken);

            Assert.IsTrue(result.Value);
            Assert.AreEqual(255, changed.ByteProp);
        }

        [TestMethod]
        [FullTrustTest]
        [Description("Verify invoke operation parameters using supported predefined types")]
        public async Task InvokeOperationParams_TestPredefined()
        {
            var provider = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            await provider.LoadAsync(provider.GetMixedTypesQuery(), TestContext.CancellationToken);
            var changed = provider.MixedTypes.Single(t => t.ID == "MixedType_Max");
            var values = provider.MixedTypes.Single(t => t.ID == "MixedType_Other");

            var result = await provider.TestPredefined_OnlineAsync(
                changed, values.StringProp, values.DecimalProp, values.DateTimeProp, values.TimeSpanProp, values.StringsProp,
                values.UriProp, values.GuidProp, values.BinaryProp, values.XElementProp, values.ByteArrayProp, values.EnumProp,
                values.GuidsProp, values.UInt64sProp, values.DateTimeOffsetProp, TestContext.CancellationToken);

            Assert.IsTrue(result.Value);
        }

        [TestMethod]
        [FullTrustTest]
        [Description("Verify invoke operation parameters using supported nullable types")]
        public async Task InvokeOperationParams_TestNullable()
        {
            var provider = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);
            await provider.LoadAsync(provider.GetMixedTypesQuery(), TestContext.CancellationToken);
            var changed = provider.MixedTypes.Single(t => t.ID == "MixedType_Max");
            var values = provider.MixedTypes.Single(t => t.ID == "MixedType_Other");

            var result = await provider.TestNullable_OnlineAsync(
                changed, values.NullableBooleanProp, values.NullableByteProp, values.NullableSByteProp, values.NullableInt16Prop,
                values.NullableUInt16Prop, values.NullableInt32Prop, values.NullableUInt32Prop, values.NullableInt64Prop,
                values.NullableUInt64Prop, values.NullableCharProp, values.NullableDoubleProp, values.NullableSingleProp,
                values.NullableDecimalProp, values.NullableDateTimeProp, values.NullableTimeSpanProp, values.NullableGuidProp,
                values.NullableEnumProp, values.NullableTimeSpanListProp, values.NullableDateTimeOffsetProp,
                TestContext.CancellationToken);

            Assert.IsTrue(result.Value);
        }

        [TestMethod]
        [FullTrustTest]
        [Description("Verify invoke operation using different primitive return types")]
        public async Task InvokeOperationReturn_TestPrimitive()
        {
            var provider = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            await VerifyOnlineMethodReturn<bool>(provider, provider.ReturnsBoolean_OnlineAsync, "ReturnsBoolean_Online", true);
            await VerifyOnlineMethodReturn<byte>(provider, provider.ReturnsByte_OnlineAsync, "ReturnsByte_Online", 123);
            await VerifyOnlineMethodReturn<sbyte>(provider, provider.ReturnsSByte_OnlineAsync, "ReturnsSByte_Online", 123);
            await VerifyOnlineMethodReturn<short>(provider, provider.ReturnsInt16_OnlineAsync, "ReturnsInt16_Online", 123);
            await VerifyOnlineMethodReturn<ushort>(provider, provider.ReturnsUInt16_OnlineAsync, "ReturnsUInt16_Online", 123);
            await VerifyOnlineMethodReturn<int>(provider, provider.ReturnsInt32_OnlineAsync, "ReturnsInt32_Online", 123);
            await VerifyOnlineMethodReturn<uint>(provider, provider.ReturnsUInt32_OnlineAsync, "ReturnsUInt32_Online", 123);
            await VerifyOnlineMethodReturn<long>(provider, provider.ReturnsInt64_OnlineAsync, "ReturnsInt64_Online", 123L);
            await VerifyOnlineMethodReturn<ulong>(provider, provider.ReturnsUInt64_OnlineAsync, "ReturnsUInt64_Online", 123UL);
            await VerifyOnlineMethodReturn<double>(provider, provider.ReturnsDouble_OnlineAsync, "ReturnsDouble_Online", 123.123);
            await VerifyOnlineMethodReturn<float>(provider, provider.ReturnsSingle_OnlineAsync, "ReturnsSingle_Online", 123.123f);
            await VerifyOnlineMethodReturn<char>(provider, provider.ReturnsChar_OnlineAsync, "ReturnsChar_Online", (char)123);
            await VerifyOnlineMethodReturn<TimeSpan>(provider, provider.ReturnsTimeSpan_OnlineAsync, "ReturnsTimeSpan_Online", TimeSpan.FromSeconds(123));
            await VerifyOnlineMethodReturn<IEnumerable<string>>(provider, provider.ReturnsStrings_OnlineAsync, "ReturnsStrings_Online", ["hello", "world"]);
            await VerifyOnlineMethodReturn<DateTime[]>(provider, provider.ReturnsDateTimes_OnlineAsync, "ReturnsDateTimes_Online", new[] { new DateTime(2009, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2009, 1, 6, 0, 5, 0, DateTimeKind.Utc) });
            await VerifyOnlineMethodReturn<DateTimeOffset[]>(provider, provider.ReturnsDateTimeOffsets_OnlineAsync, "ReturnsDateTimeOffsets_Online", new[] { new DateTimeOffset(new DateTime(2009, 1, 1), new TimeSpan(3, 0, 0)), new DateTimeOffset(new DateTime(2009, 1, 6, 0, 5, 0), new TimeSpan(-6, 10, 0)) });
            await VerifyOnlineMethodReturn<IEnumerable<TimeSpan>>(provider, provider.ReturnsTimeSpans_OnlineAsync, "ReturnsTimeSpans_Online", new[] { TimeSpan.FromSeconds(123), TimeSpan.FromMinutes(3) });
            await VerifyOnlineMethodReturn<Uri>(provider, provider.ReturnsUri_OnlineAsync, "ReturnsUri_Online", new Uri("http://localhost"));
            await VerifyOnlineMethodReturn<char>(provider, provider.ReturnsChar_OnlineAsync, "ReturnsChar_Online", (char)0);
        }

        [TestMethod]
        public async Task InvokeOperationReturn_TestBigString()
        {
            var provider = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            await VerifyOnlineMethodReturn<string>(provider, provider.ReturnsString_OnlineAsync, "ReturnsString_Online", new string('x', 10000));
        }

        [TestMethod]
        [FullTrustTest]
        [Description("Verify invoke operation using different predefined return types")]
        public async Task InvokeOperationReturn_TestPredefined()
        {
            var provider = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            await VerifyOnlineMethodReturn<string>(provider, provider.ReturnsString_OnlineAsync, "ReturnsString_Online", "Hello There!");
            await VerifyOnlineMethodReturn<decimal>(provider, provider.ReturnsDecimal_OnlineAsync, "ReturnsDecimal_Online", 123m);
            await VerifyOnlineMethodReturn<Guid>(provider, provider.ReturnsGuid_OnlineAsync, "ReturnsGuid_Online", new Guid("12345678-1234-1234-1234-123456789012"));
            await VerifyOnlineMethodReturn<DateTime>(provider, provider.ReturnsDateTime_OnlineAsync, "ReturnsDateTime_Online", new DateTime(2009, 9, 10));
            await VerifyOnlineMethodReturn<DateTimeOffset>(provider, provider.ReturnsDateTimeOffset_OnlineAsync, "ReturnsDateTimeOffset_Online", new DateTimeOffset(new DateTime(2009, 1, 1), new TimeSpan(-3, 0, 0)));
            await VerifyOnlineMethodReturn<byte[]>(provider, provider.ReturnsByteArray_OnlineAsync, "ReturnsByteArray_Online", new byte[] { 111, 222 });
            await VerifyOnlineMethodReturn<byte[]>(provider, provider.ReturnsBinary_OnlineAsync, "ReturnsBinary_Online", new byte[] { 111, 222 });
            await VerifyOnlineMethodReturn<TestEnum>(provider, provider.ReturnsEnum_OnlineAsync, "ReturnsEnum_Online", TestEnum.Value1);
            await VerifyOnlineMethodReturn<TestEnum>(provider, provider.ReturnsEnum_OnlineAsync, "ReturnsEnum_Online", TestEnum.Value1 | TestEnum.Value2);
        }

        [TestMethod]
        [FullTrustTest]
        [Description("Verify invoke operation using nullable return types")]
        public async Task InvokeOperationReturn_TestNullable()
        {
            var provider = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            await VerifyOnlineMethodReturn<bool?>(provider, provider.ReturnsNullableBoolean_OnlineAsync, "ReturnsNullableBoolean_Online", true);
            await VerifyOnlineMethodReturn<byte?>(provider, provider.ReturnsNullableByte_OnlineAsync, "ReturnsNullableByte_Online", 123);
            await VerifyOnlineMethodReturn<sbyte?>(provider, provider.ReturnsNullableSByte_OnlineAsync, "ReturnsNullableSByte_Online", 123);
            await VerifyOnlineMethodReturn<short?>(provider, provider.ReturnsNullableInt16_OnlineAsync, "ReturnsNullableInt16_Online", 123);
            await VerifyOnlineMethodReturn<ushort?>(provider, provider.ReturnsNullableUInt16_OnlineAsync, "ReturnsNullableUInt16_Online", 123);
            await VerifyOnlineMethodReturn<int?>(provider, provider.ReturnsNullableInt32_OnlineAsync, "ReturnsNullableInt32_Online", 123);
            await VerifyOnlineMethodReturn<uint?>(provider, provider.ReturnsNullableUInt32_OnlineAsync, "ReturnsNullableUInt32_Online", 123);
            await VerifyOnlineMethodReturn<long?>(provider, provider.ReturnsNullableInt64_OnlineAsync, "ReturnsNullableInt64_Online", 123L);
            await VerifyOnlineMethodReturn<ulong?>(provider, provider.ReturnsNullableUInt64_OnlineAsync, "ReturnsNullableUInt64_Online", 123UL);
            await VerifyOnlineMethodReturn<double?>(provider, provider.ReturnsNullableDouble_OnlineAsync, "ReturnsNullableDouble_Online", 123.123);
            await VerifyOnlineMethodReturn<float?>(provider, provider.ReturnsNullableSingle_OnlineAsync, "ReturnsNullableSingle_Online", 123.123f);
            await VerifyOnlineMethodReturn<char?>(provider, provider.ReturnsNullableChar_OnlineAsync, "ReturnsNullableChar_Online", (char)123);
            await VerifyOnlineMethodReturn<decimal?>(provider, provider.ReturnsNullableDecimal_OnlineAsync, "ReturnsNullableDecimal_Online", 123m);
            await VerifyOnlineMethodReturn<Guid?>(provider, provider.ReturnsNullableGuid_OnlineAsync, "ReturnsNullableGuid_Online", new Guid("12345678-1234-1234-1234-123456789012"));
            await VerifyOnlineMethodReturn<DateTime?>(provider, provider.ReturnsNullableDateTime_OnlineAsync, "ReturnsNullableDateTime_Online", new DateTime(2009, 9, 10));
            await VerifyOnlineMethodReturn<DateTimeOffset?>(provider, provider.ReturnsNullableDateTimeOffset_OnlineAsync, "ReturnsNullableDateTimeOffset_Online", new DateTimeOffset(new DateTime(2009, 1, 1), new TimeSpan(3, 0, 0)));
            await VerifyOnlineMethodReturn<TestEnum?>(provider, provider.ReturnsNullableEnum_OnlineAsync, "ReturnsNullableEnum_Online", TestEnum.Value1);
            await VerifyOnlineMethodReturn<TestEnum?>(provider, provider.ReturnsNullableEnum_OnlineAsync, "ReturnsNullableEnum_Online", TestEnum.Value1 | TestEnum.Value2);
        }

        [TestMethod]
        public async Task InvokeOperationReturn_TestNullable_WithNull()
        {
            var provider = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            await VerifyOnlineMethodReturn<bool?>(provider, provider.ReturnsNullableBoolean_OnlineAsync, "ReturnsNullableBoolean_Online", null);
            await VerifyOnlineMethodReturn<byte?>(provider, provider.ReturnsNullableByte_OnlineAsync, "ReturnsNullableByte_Online", null);
            await VerifyOnlineMethodReturn<sbyte?>(provider, provider.ReturnsNullableSByte_OnlineAsync, "ReturnsNullableSByte_Online", null);
            await VerifyOnlineMethodReturn<short?>(provider, provider.ReturnsNullableInt16_OnlineAsync, "ReturnsNullableInt16_Online", null);
            await VerifyOnlineMethodReturn<ushort?>(provider, provider.ReturnsNullableUInt16_OnlineAsync, "ReturnsNullableUInt16_Online", null);
            await VerifyOnlineMethodReturn<int?>(provider, provider.ReturnsNullableInt32_OnlineAsync, "ReturnsNullableInt32_Online", null);
            await VerifyOnlineMethodReturn<uint?>(provider, provider.ReturnsNullableUInt32_OnlineAsync, "ReturnsNullableUInt32_Online", null);
            await VerifyOnlineMethodReturn<long?>(provider, provider.ReturnsNullableInt64_OnlineAsync, "ReturnsNullableInt64_Online", null);
            await VerifyOnlineMethodReturn<ulong?>(provider, provider.ReturnsNullableUInt64_OnlineAsync, "ReturnsNullableUInt64_Online", null);
            await VerifyOnlineMethodReturn<double?>(provider, provider.ReturnsNullableDouble_OnlineAsync, "ReturnsNullableDouble_Online", null);
            await VerifyOnlineMethodReturn<float?>(provider, provider.ReturnsNullableSingle_OnlineAsync, "ReturnsNullableSingle_Online", null);
            await VerifyOnlineMethodReturn<char?>(provider, provider.ReturnsNullableChar_OnlineAsync, "ReturnsNullableChar_Online", null);
            await VerifyOnlineMethodReturn<decimal?>(provider, provider.ReturnsNullableDecimal_OnlineAsync, "ReturnsNullableDecimal_Online", null);
            await VerifyOnlineMethodReturn<Guid?>(provider, provider.ReturnsNullableGuid_OnlineAsync, "ReturnsNullableGuid_Online", null);
            await VerifyOnlineMethodReturn<DateTime?>(provider, provider.ReturnsNullableDateTime_OnlineAsync, "ReturnsNullableDateTime_Online", null);
            await VerifyOnlineMethodReturn<DateTimeOffset?>(provider, provider.ReturnsNullableDateTimeOffset_OnlineAsync, "ReturnsNullableDateTimeOffset_Online", null);
            await VerifyOnlineMethodReturn<TestEnum?>(provider, provider.ReturnsNullableEnum_OnlineAsync, "ReturnsNullableEnum_Online", null);
        }

        [TestMethod]
        public async Task InvokeOperationReturn_Strings_RoundTrip()
        {
            var provider = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            await VerifyOnlineMethodReturn<string>(provider, provider.ReturnsString_OnlineAsync, "ReturnsString_Online", null);
            await VerifyOnlineMethodReturn<string>(provider, provider.ReturnsString_OnlineAsync, "ReturnsString_Online", string.Empty);
            await VerifyOnlineMethodReturn<string>(provider, provider.ReturnsString_OnlineAsync, "ReturnsString_Online", "null");
            await VerifyOnlineMethodReturn<string>(provider, provider.ReturnsString_OnlineAsync, "ReturnsString_Online", "$null");
            await VerifyOnlineMethodReturn<string>(provider, provider.ReturnsString_OnlineAsync, "ReturnsString_Online", "%escape me, %22 test & good 2520");
        }

        [TestMethod]
        [Description("Verify Invoke operations with side effects use POST.")]
        public async Task InvokeOperation_HasSideEffects()
        {
            var provider = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            var result = await provider.ReturnHttpMethodWithSideEffects_OnlineAsync(TestContext.CancellationToken);

            Assert.AreEqual("POST", result.Value);
        }

        [TestMethod]
        [Description("Verify Invoke operations without side effects use GET.")]
        public async Task InvokeOperation_HasNoSideEffects()
        {
            var provider = new TestProvider_Scenarios(TestURIs.TestProvider_Scenarios);

            var result = await provider.ReturnHttpMethodWithoutSideEffects_OnlineAsync(TestContext.CancellationToken);

            Assert.AreEqual("GET", result.Value);
        }

        private async Task VerifyOnlineMethodReturn<T>(
            TestProvider_Scenarios provider,
            Func<T, CancellationToken, Task<InvokeResult<T>>> testMethod,
            string operationName,
            T inputValue)
        {
            InvokeResult<T> result = await testMethod(inputValue, TestContext.CancellationToken);
            AssertValuesAreEqual(inputValue, result.Value);

            var parameters = new Dictionary<string, object> { ["value"] = inputValue };
            InvokeCompletedResult getResult = await provider.DomainClient.InvokeAsync(
                new InvokeArgs(operationName, typeof(T), parameters, hasSideEffects: false),
                TestContext.CancellationToken);
            Assert.IsEmpty(getResult.ValidationErrors);
            AssertValuesAreEqual(inputValue, getResult.ReturnValue);
        }

        private static TestEntityForInvokeOperations[] CreateInvokeEntities() =>
        [
            new() { Key = 1, StrProp = "Str1", CTProp = new TestCT { CTProp1 = 11, CTProp2 = "CtStr1" } },
            new() { Key = 2, StrProp = "Str1", CTProp = new TestCT { CTProp1 = 22, CTProp2 = "CtStr2" } },
            new() { Key = 3, StrProp = "Str1", CTProp = new TestCT { CTProp1 = 33, CTProp2 = "CtStr3" } },
        ];

        private static void AssertEntitiesEqual(
            TestEntityForInvokeOperations[] expected,
            IEnumerable<TestEntityForInvokeOperations> actual)
        {
            TestEntityForInvokeOperations[] actualArray = actual.ToArray();
            Assert.HasCount(expected.Length, actualArray);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.AreEqual(expected[i].Key, actualArray[i].Key);
                Assert.AreEqual(expected[i].StrProp, actualArray[i].StrProp);
                Assert.AreEqual(expected[i].CTProp.CTProp1, actualArray[i].CTProp.CTProp1);
                Assert.AreEqual(expected[i].CTProp.CTProp2, actualArray[i].CTProp.CTProp2);
            }
        }

        private static void AssertValuesAreEqual<T>(T expected, object actual)
        {
            if (expected == null)
            {
                Assert.IsNull(actual);
                return;
            }

            Assert.IsNotNull(actual);
            if (TypeUtility.FindIEnumerable(typeof(T)) == null)
            {
                Assert.AreEqual(expected.GetType(), actual.GetType());
            }
            else
            {
                Assert.AreEqual(TypeUtility.GetElementType(expected.GetType()), TypeUtility.GetElementType(actual.GetType()));
            }

            if (TypeUtility.GetNonNullableType(typeof(T)) == typeof(DateTime))
            {
                DateTime expectedDate = (DateTime)(object)expected;
                DateTime actualDate = (DateTime)actual;
                Assert.AreEqual(expectedDate.Kind, actualDate.Kind);
                Assert.AreEqual(expectedDate, actualDate);
            }
            else if (TypeUtility.GetNonNullableType(typeof(T)) == typeof(DateTimeOffset))
            {
                DateTimeOffset expectedDate = (DateTimeOffset)(object)expected;
                DateTimeOffset actualDate = (DateTimeOffset)actual;
                Assert.AreEqual(expectedDate.Offset.Ticks, actualDate.Offset.Ticks);
                Assert.AreEqual(expectedDate, actualDate);
            }
            else if (expected is byte[] expectedBytes)
            {
                byte[] actualBytes = (byte[])actual;
                Assert.HasCount(expectedBytes.Length, actualBytes);
                for (int i = 0; i < expectedBytes.Length; i++)
                {
                    Assert.AreEqual(expectedBytes[i], actualBytes[i]);
                }
            }
            else if (TypeUtility.IsPredefinedListType(typeof(T)))
            {
                Assert.IsTrue(((IEnumerable)expected).Cast<object>().SequenceEqual(((IEnumerable)actual).Cast<object>()));
            }
            else
            {
                Assert.AreEqual(expected, actual);
            }
        }

        public TestContext TestContext { get; set; }
    }
}
