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
    }
}
