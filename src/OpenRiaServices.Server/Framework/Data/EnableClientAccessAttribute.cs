using System;

namespace OpenRiaServices.Server
{
    /// <summary>
    /// Attribute used to mark a <see cref="DomainService"/> as 
    /// accessible to clients.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public sealed class EnableClientAccessAttribute : Attribute
    {
        #region Constructors

        /// <summary>
        /// Initializes a new instance of the <see cref="EnableClientAccessAttribute"/> class.
        /// </summary>
        public EnableClientAccessAttribute() { }

        #endregion
    }
}
