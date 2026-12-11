using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Reflection;
using OpenRiaServices.Server;

#nullable enable

namespace OpenRiaServices.Tools
{
    /// <summary>
    /// A collection of code generation utilities.
    /// </summary>
    internal static partial class SharedCodeGenUtilities
    {
        /// <summary>
        /// Determines whether a query or invoke operation has method or parameter validation.
        /// Parameter objects are not recursively validated by DomainContext.ValidateMethod.
        /// </summary>
        public static bool MethodRequiresValidation(DomainOperationEntry operation)
            => operation.Attributes.OfType<ValidationAttribute>().Any()
                || operation.Parameters.Any(parameter => parameter.Attributes.OfType<ValidationAttribute>().Any());

        /// <summary>Gets entity-set and entity-action parameter types not covered by generated contract method signatures.</summary>
        public static IEnumerable<Type> GetAssociatedShapeTypes(DomainServiceDescription description, Func<Type, Type> translateType)
        {
            var contractTypes = new HashSet<Type>();
            var associatedTypes = new HashSet<Type>(description.RootEntityTypes);
            foreach (DomainOperationEntry operation in description.DomainOperationEntries)
            {
                if (operation.Operation == DomainOperation.Custom)
                {
                    // The submit contract transports these as objects, but the client serializes them
                    // using the exact generated parameter types, including collections and nullable types.
                    foreach (DomainOperationParameter parameter in GetEntityActionParameters(operation))
                        associatedTypes.Add(translateType(parameter.ParameterType));
                    continue;
                }

                if (operation.Operation is not (DomainOperation.Query or DomainOperation.Invoke))
                    continue;

                AddContractType(translateType(operation.Operation == DomainOperation.Query && operation.ReturnType != typeof(void)
                    ? operation.AssociatedType!
                    : operation.ReturnType));
                foreach (DomainOperationParameter parameter in operation.Parameters)
                    AddContractType(translateType(parameter.ParameterType));
            }

            return associatedTypes.Where(type => !contractTypes.Contains(type))
                .OrderBy(type => type.FullName, StringComparer.Ordinal);

            void AddContractType(Type type)
            {
                if (!contractTypes.Add(type))
                    return;

                if (type.IsArray)
                    AddContractType(type.GetElementType()!);
                else if (type.IsGenericType)
                    foreach (Type argument in type.GetGenericArguments())
                        AddContractType(argument);
            }
        }

        /// <summary>Gets the submitted action arguments, excluding the entity on which the action is invoked.</summary>
        public static IEnumerable<DomainOperationParameter> GetEntityActionParameters(DomainOperationEntry operation)
            => operation.Parameters.Skip(1);

        /// <summary>Gets the endpoint route pattern declared by the assembly, if any.</summary>
        public static EndpointRoutePattern? TryGetRoutePatternFromAssembly(Assembly assembly)
        {
            if(assembly?.CustomAttributes.FirstOrDefault(cad => cad.AttributeType.FullName ==  "OpenRiaServices.Hosting.AspNetCore.DomainServiceEndpointRoutePatternAttribute")
                        is { ConstructorArguments: [var constructorArgument] } )
            {
                return (EndpointRoutePattern)Convert.ToInt32(constructorArgument.Value, CultureInfo.InvariantCulture);
            }
            return null;
        }
    }
}
