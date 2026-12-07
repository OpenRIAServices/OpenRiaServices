using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using OpenRiaServices.Server;

namespace OpenRiaServices.Tools
{
    /// <summary>
    /// A collection of code generation utilities.
    /// </summary>
    internal static partial class SharedCodeGenUtilities
    {
        /// <summary>Gets the entity-set types that are not already named in generated contract method signatures.</summary>
        public static IEnumerable<Type> GetAssociatedEntityShapeTypes(DomainServiceDescription description)
        {
            var contractTypes = new HashSet<Type>();
            foreach (DomainOperationEntry operation in description.DomainOperationEntries)
            {
                if (operation.Operation is not (DomainOperation.Query or DomainOperation.Invoke))
                    continue;

                AddContractType(operation.Operation == DomainOperation.Query && operation.ReturnType != typeof(void)
                    ? operation.AssociatedType
                    : operation.ReturnType);
                foreach (DomainOperationParameter parameter in operation.Parameters)
                    AddContractType(parameter.ParameterType);
            }

            return description.RootEntityTypes.Where(type => !contractTypes.Contains(type))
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
