using System;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using PolyType;
using PolyType.Abstractions;

#nullable enable

namespace OpenRiaServices.Client.Internal
{
    /// <summary>
    /// INTERNAL - Public API surface might change from version to version.
    /// This class caches all the interesting attributes of an property.
    /// </summary>
    /// <remarks>
    /// All instances are of type <see cref="MetaMember{TEntity, TProp}"/>, which provides strongly typed access
    /// to the property without boxing.
    /// </remarks>
    [DebuggerDisplay("Name = {Member.Name}")]
    public abstract class MetaMember
    {
        private protected MetaMember(MetaType metaType, PropertyInfo property, bool isRoundtripEntity)
        {
            this.Member = property;
            this.MetaType = metaType;

            bool hasGetter = (property.GetGetMethod() != null);

            IsCollection = TypeUtility.IsSupportedCollectionType(property.PropertyType);
            IsComplex = TypeUtility.IsSupportedComplexType(property.PropertyType);
            if (hasGetter && (property.GetSetMethod() != null))
            {
                IsDataMember = (IsComplex || TypeUtility.IsPredefinedType(property.PropertyType))
                        && !TypeUtility.IsAttributeDefined(property, typeof(IgnoreDataMemberAttribute), false)
                        && (TypeUtility.IsAttributeDefined(property, typeof(DataMemberAttribute), false)
                           || !TypeUtility.IsAttributeDefined(property.DeclaringType, typeof(DataContractAttribute), false));
            }

            if (hasGetter)
            {
                RequiresValidation = hasGetter && TypeUtility.IsAttributeDefined(property, typeof(ValidationAttribute), true);
            }

            IsExternalReference = TypeUtility.IsAttributeDefined(property, typeof(ExternalReferenceAttribute), true);
            IsKeyMember = TypeUtility.IsAttributeDefined(property, typeof(KeyAttribute), false);
            IsComposition = TypeUtility.IsAttributeDefined(property, typeof(CompositionAttribute), false);

            if (property.GetCustomAttribute<EntityAssociationAttribute>(false) is { } association)
            {
                this.AssociationAttribute = association;
            }
#pragma warning disable CS0618 // Type or member is obsolete
            // TODO: Remove fallback when code generation has used the never attribute for a little while
            else if (property.GetCustomAttribute<AssociationAttribute>(false) is { } associationAttribute)
            {
                this.AssociationAttribute = new EntityAssociationAttribute(associationAttribute.Name, associationAttribute.ThisKeyMembers.ToArray(), associationAttribute.OtherKeyMembers.ToArray())
                {
                    IsForeignKey = associationAttribute.IsForeignKey,
                };
            }
#pragma warning restore CS0618 // Type or member is obsolete

            EditableAttribute = (EditableAttribute?)property.GetCustomAttributes(typeof(EditableAttribute), false).SingleOrDefault();

            IsRoundtripMember = CheckIfRoundtripMember(this, isRoundtripEntity);
            IsMergable = CheckIfMergeableMember(this);
        }

        /// <summary>
        /// Creates a <see cref="MetaMember{TEntity, TProp}"/> for <paramref name="property"/>.
        /// </summary>
        /// <param name="metaType">The <see cref="MetaType"/> the member belongs to.</param>
        /// <param name="property">The property.</param>
        /// <param name="isRoundtripEntity"><c>true</c> if the type has a <see cref="RoundtripOriginalAttribute"/>.</param>
        /// <param name="propertyShape">
        /// The PolyType property shape for <paramref name="property"/> declared on <see cref="MetaType.Type"/>, or <c>null</c>.
        /// When specified, the member is created without using reflection to create generic types (AOT compatible).
        /// </param>
        internal static MetaMember Create(MetaType metaType, PropertyInfo property, bool isRoundtripEntity, IPropertyShape? propertyShape)
        {
            if (propertyShape != null)
            {
                return (MetaMember)propertyShape.Accept(CreateMemberVisitor.Instance, new CreateMemberState(metaType, property, isRoundtripEntity))!;
            }

            // Fallback for when no type shape is available, this is not AOT compatible
            Type propertyType = property.PropertyType;
            if (propertyType.IsByRef || propertyType.IsPointer || propertyType.ContainsGenericParameters)
            {
                // Types which cannot be used as generic arguments are never data members,
                // so they are created as object members without typed access
                propertyType = typeof(object);
            }

            Type memberType;
            try
            {
                memberType = typeof(MetaMember<,>).MakeGenericType(metaType.Type, propertyType);
            }
            catch (ArgumentException)
            {
                // ref structs (such as Span<T>) are not allowed as generic arguments
                memberType = typeof(MetaMember<,>).MakeGenericType(metaType.Type, typeof(object));
            }

            return (MetaMember)Activator.CreateInstance(memberType, BindingFlags.Instance | BindingFlags.NonPublic, binder: null,
                [metaType, property, isRoundtripEntity, null], culture: null)!;
        }

        /// <summary>
        /// Gets the name of the property
        /// </summary>
        public string Name => Member.Name;

        /// <summary>
        /// Gets the CLR type of this property
        /// </summary>
        public Type PropertyType => Member.PropertyType;

        /// <summary>
        /// Get the <see cref="MetaType"/> where the property is defined
        /// </summary>
        public MetaType MetaType { get; }

        /// <summary>
        /// Gets any <see cref="EditableAttribute"/> applied to the property, or <c>null</c>
        /// if no attribute is specified for the property
        /// </summary>
        public EditableAttribute? EditableAttribute { get; }

        /// <summary>
        /// Gets the underlying <see cref="PropertyInfo"/> for the property which this 
        /// instance represents.
        /// </summary>
        internal PropertyInfo Member { get; }

        /// <summary>
        /// Returns <c>true</c> if the property has a <see cref="AssociationAttribute"/> applied
        /// and is therefore part of a data relationship (such as a foreign key)
        /// </summary>
        public bool IsAssociationMember { get { return AssociationAttribute != null; } }

        /// <summary>
        /// Gets any <see cref="AssociationAttribute"/> applied to the property, or <c>null</c>
        /// if no attribute is specified for the property
        /// </summary>
        public EntityAssociationAttribute? AssociationAttribute { get; }

        /// <summary>
        /// Gets a value indicating whether this member is one of the supported values to send between 
        /// server and client (and it has both getter and setter).
        /// It is used to determine if it is part of the data contract between server and client. 
        /// </summary>
        public bool IsDataMember { get; }

        /// <summary>
        /// Gets a value indicating whether this member is part of the <see cref="MetaType"/>s key.
        /// </summary>
        public bool IsKeyMember { get; }

        /// <summary>
        /// Gets a value indicating whether this member is part of the <see cref="MetaType"/>s key.
        /// </summary>
        public bool IsRoundtripMember { get; }

        /// <summary>
        /// Determines whether the specified type is a complex type or a collection of
        /// complex types.
        /// </summary>
        public bool IsComplex { get; }

        /// <summary>
        /// <c>true</c> if the member is annotated with a <see cref="ExternalReferenceAttribute"/>
        /// </summary>
        public bool IsExternalReference { get; }

        /// <summary>
        /// Gets a value indicating whether this member is a supported collection type.
        /// </summary>
        public bool IsCollection { get; }

        /// <summary>
        /// Returns <c>true</c> if the member has a property validator.
        /// </summary>
        /// <remarks>The return value does not take into account whether or not the member requires
        /// type validation.</remarks>
        public bool RequiresValidation { get; }

        /// <summary>
        /// Gets a value indicating whether this member is mergable 
        /// (should be updated when loading with behaviour <see cref="LoadBehavior.MergeIntoCurrent"/> or <see cref="LoadBehavior.RefreshCurrent"/>).
        /// Supported types are mergable by default unless a <see cref="IgnoreDataMemberAttribute"/> is defined.
        /// </summary>
        public bool IsMergable { get; }

        /// <summary>
        /// <c>true</c> if the member is marked with a <see cref="CompositionAttribute"/>
        /// </summary>
        public bool IsComposition { get; }

        /// <summary>
        /// Get the value of the member
        /// </summary>
        /// <param name="instance">the instance from which the member should be accessed</param>
        /// <returns>the value of the property</returns>
        public abstract object? GetValue(object instance);

        /// <summary>
        /// Set the value of the member
        /// </summary>
        /// <param name="instance">the instance from which the member should be accessed</param>
        /// <param name="value">the value to set</param>
        public abstract void SetValue(object instance, object? value);

        /// <summary>
        /// Calls <see cref="IMetaMemberVisitor{TResult}.Visit{TEntity, TProp}(MetaMember{TEntity, TProp}, object?)"/>
        /// with the strongly typed <see cref="MetaMember{TEntity, TProp}"/>, without using reflection.
        /// </summary>
        /// <param name="visitor">The visitor to call.</param>
        /// <param name="state">Optional state passed to the visitor.</param>
        /// <returns>The result of the visitor.</returns>
        internal abstract TResult Accept<TResult>(IMetaMemberVisitor<TResult> visitor, object? state = null);
        private static bool CheckIfMergeableMember(MetaMember metaMember)
        {
            return metaMember.IsDataMember && !metaMember.IsAssociationMember;
        }

        private static bool CheckIfRoundtripMember(MetaMember metaMember, bool isRoundtripEntity)
        {
            return metaMember.IsDataMember && !metaMember.IsAssociationMember &&
                       (isRoundtripEntity || TypeUtility.IsAttributeDefined(metaMember.Member, typeof(RoundtripOriginalAttribute), false));
        }

        private sealed record CreateMemberState(MetaType MetaType, PropertyInfo Property, bool IsRoundtripEntity);

        private sealed class CreateMemberVisitor : TypeShapeVisitor
        {
            public static CreateMemberVisitor Instance { get; } = new CreateMemberVisitor();

            public override object VisitProperty<TDeclaringType, TPropertyType>(IPropertyShape<TDeclaringType, TPropertyType> propertyShape, object? state = null)
            {
                var (metaType, property, isRoundtripEntity) = (CreateMemberState)state!;
                return new MetaMember<TDeclaringType, TPropertyType>(metaType, property, isRoundtripEntity, propertyShape);
            }
        }

        /// <summary>
        /// Visitor used to access the strongly typed <see cref="MetaMember{TEntity, TProp}"/> without reflection.
        /// </summary>
        internal interface IMetaMemberVisitor<TResult>
        {
            /// <summary>
            /// Called with the strongly typed member.
            /// </summary>
            TResult Visit<TEntity, TProp>(MetaMember<TEntity, TProp> member, object? state);
        }
    }

    /// <summary>
    /// INTERNAL - Public API surface might change from version to version.
    /// <see cref="MetaMember"/> for a property of type <typeparamref name="TProp"/> declared on <typeparamref name="TEntity"/>
    /// with strongly typed access to the property.
    /// </summary>
    /// <remarks>
    /// The PolyType getter and setter from <see cref="MetaType.TypeShapeProvider"/> are used when the property is part of the type shape,
    /// otherwise (such as for associations) delegates are created using reflection.
    /// <para>
    /// <typeparamref name="TEntity"/> is always a reference type so the code is shared between all entity types,
    /// only value type properties result in separate code.
    /// </para>
    /// </remarks>
    /// <typeparam name="TEntity">The type of <see cref="MetaType"/></typeparam>
    /// <typeparam name="TProp">The property type</typeparam>
    internal sealed class MetaMember<TEntity, TProp> : MetaMember
    {
        private Getter<TEntity, TProp>? _getter;
        private Setter<TEntity, TProp>? _setter;

        internal MetaMember(MetaType metaType, PropertyInfo property, bool isRoundtripEntity, IPropertyShape<TEntity, TProp>? propertyShape)
            : base(metaType, property, isRoundtripEntity)
        {
            Debug.Assert(metaType.Type == typeof(TEntity));
            PropertyShape = propertyShape;
        }

        /// <summary>
        /// Gets the PolyType property shape, or <c>null</c> if the property is not part of the type shape.
        /// </summary>
        internal IPropertyShape<TEntity, TProp>? PropertyShape { get; }

        /// <inheritdoc />
        public override object? GetValue(object instance) => GetTypedValue(instance);

        /// <summary>
        /// Get the value of the member without boxing.
        /// </summary>
        /// <param name="instance">the instance from which the member should be accessed</param>
        /// <returns>the value of the property</returns>
        public TProp GetTypedValue(object instance)
        {
            TEntity entity = (TEntity)instance;
            return (_getter ?? InitializeGetter())(ref entity);
        }

        /// <inheritdoc />
        public override void SetValue(object instance, object? value) => SetTypedValue(instance, (TProp)value!);

        /// <summary>
        /// Set the value of the member without boxing.
        /// </summary>
        /// <param name="instance">the instance from which the member should be accessed</param>
        /// <param name="value">the value to set</param>
        public void SetTypedValue(object instance, TProp value)
        {
            TEntity entity = (TEntity)instance;
            (_setter ?? InitializeSetter())(ref entity, value);
        }

        internal override TResult Accept<TResult>(IMetaMemberVisitor<TResult> visitor, object? state = null) => visitor.Visit(this, state);

        private Getter<TEntity, TProp> InitializeGetter()
        {
            if (PropertyShape is { HasGetter: true } propertyShape)
            {
                return _getter = propertyShape.GetGetter();
            }

            MethodInfo? getMethod = Member.GetGetMethod();
            if (getMethod == null)
            {
                // These should never propagate to the user
                return _getter = static (ref TEntity _) => throw new ArgumentException("Internal error: No getter");
            }

            var getter = (Func<TEntity, TProp>)Delegate.CreateDelegate(typeof(Func<TEntity, TProp>), getMethod);
            return _getter = (ref TEntity entity) => getter(entity);
        }

        private Setter<TEntity, TProp> InitializeSetter()
        {
            if (PropertyShape is { HasSetter: true } propertyShape)
            {
                return _setter = propertyShape.GetSetter();
            }

            MethodInfo? setMethod = Member.GetSetMethod();
            if (setMethod == null)
            {
                // These should never propagate to the user
                return _setter = static (ref TEntity _, TProp _) => throw new ArgumentException("Internal error: No setter");
            }

            var setter = (Action<TEntity, TProp>)Delegate.CreateDelegate(typeof(Action<TEntity, TProp>), setMethod);
            return _setter = (ref TEntity entity, TProp value) => setter(entity, value);
        }
    }
}