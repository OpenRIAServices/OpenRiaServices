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
