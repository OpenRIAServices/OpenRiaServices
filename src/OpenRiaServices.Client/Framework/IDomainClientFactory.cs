using System;
using System.Diagnostics.CodeAnalysis;
using PolyType;

#nullable enable

namespace OpenRiaServices.Client
{
    /// <summary>
    /// Provides a way of creating <see cref="DomainClient"/>s.
    /// Use <see cref="DomainContext.DomainClientFactory"/> to change how <see cref="DomainClient"/>s are created.
    /// </summary>
    public interface IDomainClientFactory
    {
        /// <summary>
        /// Creates an <see cref="DomainClient" /> instance.
        /// </summary>
        /// <typeparam name="TService">The service contract interface.</typeparam>
        /// <param name="serviceUri">The service URI (not null).</param>
        /// <returns>A <see cref="DomainClient"/> to use when communicating with the service</returns>
        DomainClient CreateDomainClient<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods)] TService>(Uri serviceUri) where TService : class;

        /// <summary>
        /// Gets the PolyType <see cref="ITypeShapeProvider"/> for entities and complex objects.
        /// </summary>
        /// <remarks>
        /// It is used to read and write entity properties without reflection (AOT compatible) when it has
        /// shapes for the types, so it should be a source generated provider for trimmed and AOT applications.
        /// </remarks>
        #pragma warning disable CS3003 // PolyType is not CLS compliant
        ITypeShapeProvider TypeShapeProvider { get; }
        #pragma warning restore CS3003
    }
}
