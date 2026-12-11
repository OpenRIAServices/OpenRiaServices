using System;
using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using OpenRiaServices.Server;
using OpenRiaServices.Server.Test.Utilities;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace OpenRiaServices.Tools.Test
{
    /// <summary>
    /// Summary description for domain service code gen
    /// </summary>
    [TestClass]
    public class CodeGenCustomValidationAttributeTests
    {
        [TestMethod]
        [DataRow("C#")]
        [DataRow("VB")]
        public void CodeGen_MethodValidation_OnlyForAttributedOperations(string language)
        {
            ISharedCodeService sharedCode = new MockSharedCodeService(
                new[] { typeof(Mock_CG_Attr_Validator) },
                new MethodBase[] { typeof(Mock_CG_Attr_Validator).GetMethod(nameof(Mock_CG_Attr_Validator.IsMethodValid)) },
                Array.Empty<string>());
            string code = TestHelper.GenerateCodeAssertSuccess(language,
                new[] { typeof(MethodValidationDomainService) }, sharedCode);

            static string Call(string method) => $"ValidateMethod\\((typeof|GetType)\\([\\w.:]*MethodValidationDomainContext\\), \"{method}\"";

            foreach (string method in new[] { "GetEntitiesQuery", "GetEntitiesByIdQuery", "Echo", "EchoEntity" })
            {
                Assert.IsFalse(Regex.IsMatch(code, Call(method)), method);
            }

            // Only the AOT safe overload, which passes the DomainContext type, should be generated.
            Assert.IsFalse(Regex.IsMatch(code, "ValidateMethod\\(\""));
            Assert.AreEqual(1, Regex.Matches(code, Call("GetValidatedEntitiesQuery")).Count);
            Assert.AreEqual(1, Regex.Matches(code, Call("GetMethodValidatedEntitiesQuery")).Count);
            Assert.AreEqual(3, Regex.Matches(code, Call("ValidatedEcho")).Count);
            Assert.AreEqual(3, Regex.Matches(code, Call("MethodValidatedEcho")).Count);
        }

        [TestMethod]
        [Description("DomainService with multiple CustomValidationAttribute generates all")]
        public void CodeGen_Attribute_CustomValidation_Multiple()
        {

            ISharedCodeService sts = new MockSharedCodeService(
                    new Type[] {typeof(Mock_CG_Attr_Validator)},
                    new MethodBase[] {  typeof(Mock_CG_Attr_Validator).GetMethod("IsValid"),
                                        typeof(Mock_CG_Attr_Validator).GetMethod("IsValid2") },
                    Array.Empty<string>());

            string generatedCode = TestHelper.GenerateCodeAssertSuccess("C#", new Type[] { typeof(Mock_CG_Attr_Entity_Multiple_DomainService) }, sts);
            TestHelper.AssertGeneratedCodeContains(generatedCode, 
                                                    @"[CustomValidation(typeof(Mock_CG_Attr_Validator), ""IsValid"")]",
                                                    @"[CustomValidation(typeof(Mock_CG_Attr_Validator), ""IsValid2"")]");
        }

        [TestMethod]
        [Description("Verify that CustomValidationAttributes referencing non shared types are not propagated")]
        public void CodeGen_Attribute_CustomValidation_UnsharedValidator()
        {
            ConsoleLogger logger = new ConsoleLogger();
            string generatedCode = TestHelper.GenerateCode("C#", typeof(UnsharedValidatorTestEntity_DomainService), logger);
            TestHelper.AssertNoErrorsOrWarnings(logger);
            Assert.IsFalse(string.IsNullOrEmpty(generatedCode), "Expected generated code");
            TestHelper.AssertGeneratedCodeDoesNotContain(generatedCode, "typeof(UnsharedValidator)");
        }
    }

    [EnableClientAccess]
    public class MethodValidationDomainService : DomainService
    {
        public IQueryable<MethodValidationEntity> GetEntities() => Array.Empty<MethodValidationEntity>().AsQueryable();

        public IQueryable<MethodValidationEntity> GetEntitiesById(int id) => GetEntities();

        public IQueryable<MethodValidationEntity> GetValidatedEntities([Range(1, 10)] int id) => GetEntities();

        [CustomValidation(typeof(Mock_CG_Attr_Validator), nameof(Mock_CG_Attr_Validator.IsMethodValid))]
        public IQueryable<MethodValidationEntity> GetMethodValidatedEntities() => GetEntities();

        [Invoke]
        public string Echo(string value) => value;

        [Invoke]
        public MethodValidationEntity EchoEntity(MethodValidationEntity value) => value;

        [Invoke]
        public string ValidatedEcho([Required] string value) => value;

        [Invoke]
        [CustomValidation(typeof(Mock_CG_Attr_Validator), nameof(Mock_CG_Attr_Validator.IsMethodValid))]
        public string MethodValidatedEcho(string value) => value;
    }

    public class MethodValidationEntity : IValidatableObject
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public string Name { get; set; }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext) => Array.Empty<ValidationResult>();
    }

    public class Mock_CG_Attr_Validator
    {
        public static ValidationResult IsMethodValid(object value, ValidationContext context) { return ValidationResult.Success; }
        public static ValidationResult IsValid(string value, ValidationContext context) { return ValidationResult.Success; }
        public static ValidationResult IsValid2(string value) { return ValidationResult.Success; }
    }

    // No shared attribute to verify that non-shared validation is not propagated during
    // codegen
    public class UnsharedValidator
    {
        public static ValidationResult IsValid(string value, ValidationContext context)
        {
            return ValidationResult.Success;
        }
    }

    public class UnsharedValidatorTestEntity_DomainService : GenericDomainService<UnsharedValidatorTestEntity> { }

    public class UnsharedValidatorTestEntity
    {
        [Key]
        [CustomValidation(typeof(UnsharedValidator), "IsValid")]
        public string StringProperty
        {
            get;
            set;
        }
    }

    public partial class Mock_CG_Attr_Entity_Unshared_ResourceType
    {
        public Mock_CG_Attr_Entity_Unshared_ResourceType() { }

        [Key]
        [CustomValidation(typeof(Mock_CG_Attr_Validator), "IsValid", ErrorMessageResourceType = typeof(Mock_CG_Attr_Unshared_ResourceType), ErrorMessageResourceName = "StringResource")]
        public string StringProperty { get; set; }
    }


    public class Mock_CG_Attr_Unshared_ResourceType
    {
        public static string StringResource { get { return "fred"; } }
    }

    public class Mock_CG_Attr_Entity_Multiple_DomainService : GenericDomainService<Mock_CG_Attr_Entity_Multiple> { }

    public partial class Mock_CG_Attr_Entity_Multiple
    {
        public Mock_CG_Attr_Entity_Multiple() { }

        [Key]
        [CustomValidation(typeof(Mock_CG_Attr_Validator), "IsValid")]
        [CustomValidation(typeof(Mock_CG_Attr_Validator), "IsValid2")]
        public string StringProperty { get; set; }
    }

}
