using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using OpenRiaServices.Client.Internal;
using PolyType;
using PolyType.Abstractions;
using PolyType.ReflectionProvider;

#nullable enable

namespace OpenRiaServices.Client
{
    /// <summary>
    /// Maintains identity and association indexes so entity relationship resolution does not require repeatedly scanning an <see cref="EntitySet"/>.
    /// </summary>
    internal sealed partial class EntitySetIndexManager
    {
        private readonly EntitySet _entitySet;
        private readonly IdentityKeyIndex _primaryKeyIndex;
        private readonly CompositeAssociationMemberNames _primaryKeyMemberNames;
        private readonly Dictionary<CompositeAssociationMemberNames, EntityIndex> _associationIndexes = new();
        private readonly List<EntityAssociationIndex> _secondaryIndexes = new();

        public EntitySetIndexManager(EntitySet entitySet)
        {
            _entitySet = entitySet ?? throw new ArgumentNullException(nameof(entitySet));
            MetaType metaType = MetaType.GetMetaType(entitySet.EntityType);
            _primaryKeyIndex = IdentityKeyIndex.Create(metaType.KeyMembers);
            _primaryKeyMemberNames = new CompositeAssociationMemberNames(metaType.KeyMembers.Select(static member => member.Name).ToArray());
            // Allow primary key to be used as index for association properties
            _associationIndexes.Add(
                _primaryKeyMemberNames,
                _primaryKeyIndex);
        }

        public void Clear()
        {
            _primaryKeyIndex.Clear();

            foreach (EntityAssociationIndex index in _secondaryIndexes)
            {
                index.Clear();
            }
        }

        /// <summary>
        /// Lookup an entity by identity. Returns <see langword="true"/> if the entity was found; otherwise, <see langword="false"/>.
        /// </summary>
        public bool TryGetByPrimary(object identity, [NotNullWhen(true)] out Entity? entity)
        {
            return _primaryKeyIndex.TryGetValue(identity, out entity);
        }

        /// <summary>
        /// Lookup currently tracked entity (if any) with the same identity as the provided entity
        /// </summary>
        public bool TryGetByPrimary(Entity identity, bool throwOnNull, [NotNullWhen(true)] out Entity? entity)
        {
            return _primaryKeyIndex.TryGetByIdentity(identity, throwOnNull, out entity);
        }

        /// <summary>
        /// Add entity to primary index, throwing if an entity with the same identity is already tracked.
        /// </summary>
        public void AddPrimary(Entity entity)
        {
            _primaryKeyIndex.Add(entity);
        }

        /// <summary>
        /// Removes an entity from primary index, does nothing if the entity does not already exist.
        /// </summary>
        public void RemovePrimary(Entity entity)
        {
            _primaryKeyIndex.Remove(entity);
        }

        public void AddAssociationEntity(Entity entity)
        {
            if (!ShouldIndexEntity(entity))
            {
                return;
            }

            foreach (EntityAssociationIndex index in _secondaryIndexes)
            {
                index.Add(entity);
            }
        }

        public void RemoveAssociationEntity(Entity entity)
        {
            foreach (EntityAssociationIndex index in _secondaryIndexes)
            {
                index.Remove(entity);
            }
        }

        public void UpdateAssociationIndexes(Entity entity, string propertyName)
        {
            if (_primaryKeyMemberNames.Contains(propertyName) && ShouldIndexEntity(entity))
            {
                _primaryKeyIndex.Update(entity, propertyName);
            }

            foreach (EntityAssociationIndex index in _secondaryIndexes)
            {
                index.Update(entity, propertyName);
            }
        }

        public bool TryGetAssociationEntities(EntityAssociationAttribute association, Entity sourceEntity, out IEnumerable<Entity>? entities)
        {
            if (!TryGetAssociationIndex(association, out EntityIndex? index))
            {
                entities = null;
                return false;
            }

            return index.TryLookup(association, sourceEntity, out entities);
        }

        public bool TryGetAssociationEntity<TEntity>(EntityAssociationAttribute association, Entity sourceEntity, out TEntity? entity)
            where TEntity : Entity
        {
            if (!TryGetAssociationIndex(association, out EntityIndex? index))
            {
                entity = null;
                return false;
            }

            return index.TryLookup(association, sourceEntity, out entity);
        }

        private void LoadAssociationIndex(EntityAssociationIndex index)
        {
            foreach (Entity entity in _entitySet.List)
                index.Add(entity);
        }

        private bool TryGetAssociationIndex(EntityAssociationAttribute association, [NotNullWhen(true)] out EntityIndex? index)
        {
            if (association.ThisKeyMembers.Count != association.OtherKeyMembers.Count)
            {
                index = null;
                return false;
            }

            CompositeAssociationMemberNames memberNames = new(association.OtherKeyMembers);
            if (_associationIndexes.TryGetValue(memberNames, out index))
            {
                return true;
            }

            MetaType metaType = MetaType.GetMetaType(_entitySet.EntityType);
            var keyMembers = association.OtherKeyMembers;
            if (keyMembers.Count == 1)
            {
                string memberName = keyMembers[0];
                MetaMember? member = metaType[memberName];
                if (member == null)
                {
                    index = null;
                    return false;
                }

                index = SingleValueIndex.Create(member);
            }
            else
            {
                MetaMember[] members = new MetaMember[keyMembers.Count];
                for (int i = 0; i < keyMembers.Count; i++)
                {
                    MetaMember? member = metaType[keyMembers[i]];
                    if (member == null)
                    {
                        index = null;
                        return false;
                    }

                    members[i] = member;
                }

                index = new CompositeAssociationEntityIndex(memberNames, members);
            }

            EntityAssociationIndex secondaryIndex = (EntityAssociationIndex)index;
            LoadAssociationIndex(secondaryIndex);
            _secondaryIndexes.Add(secondaryIndex);
            _associationIndexes.Add(memberNames, index);
            return true;
        }

        private static bool ShouldIndexEntity(Entity entity)
        {
            // A deleted entity will have EntitySet null
            return entity.EntitySet != null && entity.EntityState != EntityState.New;
        }

        /// <summary>
        /// Defines the lifecycle operations shared by lazily-created association indexes.
        /// </summary>
        private abstract class EntityIndex
        {
            /// <summary>
            /// Removes all cached relationship mappings when the owning entity set is reset.
            /// </summary>
            public abstract void Clear();

            /// <summary>
            /// Adds an entity to this index when its current state can participate in association resolution.
            /// </summary>
            /// <param name="entity">The entity to index.</param>
            public abstract void Add(Entity entity);

            /// <summary>
            /// Removes an entity's cached relationship mapping when it no longer belongs in this index.
            /// </summary>
            /// <param name="entity">The entity to remove.</param>
            public abstract void Remove(Entity entity);

            /// <summary>
            /// Uses the source entity's association key to query a compatible index.
            /// </summary>
            /// <param name="association">The association that identifies the source members.</param>
            /// <param name="sourceEntity">The entity that provides the lookup key.</param>
            /// <param name="entities">The matching entities when the lookup is supported.</param>
            /// <returns><see langword="true"/> when the association can be queried; otherwise, <see langword="false"/>.</returns>
            public abstract bool TryLookup(EntityAssociationAttribute association, Entity sourceEntity, [NotNullWhen(true)] out IEnumerable<Entity>? entities);

            /// <summary>
            /// Uses the source entity's association key to query an index that can contain at most one matching entity.
            /// </summary>
            /// <param name="association">The association that identifies the source members.</param>
            /// <param name="sourceEntity">The entity that provides the lookup key.</param>
            /// <param name="entity">The matching entity, or <see langword="null"/> when no or multiple entities match.</param>
            /// <returns><see langword="true"/> when the association can be queried; otherwise, <see langword="false"/>.</returns>
            public virtual bool TryLookup<TEntity>(EntityAssociationAttribute association, Entity sourceEntity, out TEntity? entity)
                where TEntity : Entity
            {
                entity = null;

                if (TryLookup(association, sourceEntity, out IEnumerable<Entity>? entities))
                {
                    foreach (var e in entities)
                    {
                        if (e is not TEntity candidate)
                            continue;

                        // There were multiple matches, return null
                        if (entity != null)
                        {
                            entity = null;
                            break;
                        }
                        entity = candidate;
                    }

                    return true;
                }

                return false;
            }
        }

        private abstract class EntityAssociationIndex : EntityIndex
        {
            /// <summary>
            /// Reconciles an entity's mapping after a property or state change, avoiding a full index rebuild.
            /// </summary>
            /// <param name="entity">The changed entity.</param>
            /// <param name="propertyName">The name of the changed property.</param>
            public abstract void Update(Entity entity, string propertyName);
        }

        /// <summary>
        /// Indexes entities by one association member while retaining each entity's previous key to support incremental updates.
        /// </summary>
        private sealed class SingleValueIndex<TKey> : EntityAssociationIndex where TKey : notnull
        {
            private readonly string _memberName;
            private readonly KeyAccessor<TKey> _keyAccessor;
            private readonly Dictionary<TKey, List<Entity>> _entitiesByKey = new(EqualityComparer<TKey>.Default);
            private readonly Dictionary<Entity, SingleValueIndexKey<TKey>> _keysByEntity = new(ReferenceEqualityComparer<Entity>.Instance);
            private List<Entity>? _entitiesWithNullKey;

            public SingleValueIndex(string memberName, KeyAccessor<TKey> keyAccessor)
            {
                _memberName = memberName;
                _keyAccessor = keyAccessor;
            }

            public override void Clear()
            {
                _entitiesByKey.Clear();
                _keysByEntity.Clear();
                _entitiesWithNullKey = null;
            }

            public override void Add(Entity entity)
            {
                if (!ShouldIndexEntity(entity))
                {
                    return;
                }

                AddOrUpdateEntity(entity);
            }

            public override void Remove(Entity entity)
            {
                if (_keysByEntity.TryGetValue(entity, out SingleValueIndexKey<TKey> key))
                {
                    RemoveFromBucket(key, entity);
                    _keysByEntity.Remove(entity);
                }
            }

            public override void Update(Entity entity, string propertyName)
            {
                if (propertyName != nameof(Entity.EntityState)
                    && !string.Equals(propertyName, _memberName, StringComparison.Ordinal))
                {
                    return;
                }

                if (!ShouldIndexEntity(entity))
                {
                    Remove(entity);
                    return;
                }

                AddOrUpdateEntity(entity);
            }

            public IEnumerable<Entity> Lookup(TKey key)
            {
                if (_entitiesByKey.TryGetValue(key, out List<Entity>? entities))
                {
                    return entities;
                }

                return Array.Empty<Entity>();
            }

            public IEnumerable<Entity> LookupNull()
            {
                if (_entitiesWithNullKey != null)
                {
                    return _entitiesWithNullKey;
                }

                return Array.Empty<Entity>();
            }

            public override bool TryLookup(EntityAssociationAttribute association, Entity sourceEntity, [NotNullWhen(true)] out IEnumerable<Entity>? entities)
            {
                var thisKeyMembes = association.ThisKeyMembers;

                if (thisKeyMembes.Count == 1
                    && sourceEntity.MetaType[thisKeyMembes[0]] is MetaMember sourceMember
                    && KeyAccessors.Get(sourceMember) is KeyAccessor<TKey> typedAccessor)
                {
                    entities = typedAccessor(sourceEntity, out TKey? key)
                        ? Lookup(key)
                        : LookupNull();
                    return true;
                }

                // Types does not match, so we cannot perform the lookup. This is a programming error, so throw an exception.
                entities = null;
                return false;
            }

            private void AddOrUpdateEntity(Entity entity)
            {
                SingleValueIndexKey<TKey> newKey = CreateKey(entity);
                if (_keysByEntity.TryGetValue(entity, out SingleValueIndexKey<TKey> existingKey))
                {
                    if (existingKey.Equals(newKey))
                    {
                        return;
                    }

                    RemoveFromBucket(existingKey, entity);
                }

                GetOrCreateBucket(newKey).Add(entity);
                _keysByEntity[entity] = newKey;
            }

            private SingleValueIndexKey<TKey> CreateKey(Entity entity)
            {
                return _keyAccessor(entity, out TKey? key)
                    ? SingleValueIndexKey<TKey>.Create(key)
                    : SingleValueIndexKey<TKey>.Null;
            }

            private List<Entity> GetOrCreateBucket(SingleValueIndexKey<TKey> key)
            {
                if (!key.HasValue)
                {
                    return _entitiesWithNullKey ??= new List<Entity>();
                }

                if (!_entitiesByKey.TryGetValue(key.Value, out List<Entity>? entities))
                {
                    entities = new List<Entity>();
                    _entitiesByKey.Add(key.Value, entities);
                }

                return entities;
            }

            private void RemoveFromBucket(SingleValueIndexKey<TKey> key, Entity entity)
            {
                List<Entity>? entities;
                if (!key.HasValue)
                {
                    entities = _entitiesWithNullKey;
                }
                else if (!_entitiesByKey.TryGetValue(key.Value, out entities))
                {
                    return;
                }

                if (entities == null)
                {
                    return;
                }

                if (entities.Remove(entity) && entities.Count == 0)
                {
                    if (!key.HasValue)
                    {
                        _entitiesWithNullKey = null;
                    }
                    else
                    {
                        _entitiesByKey.Remove(key.Value);
                    }
                }
            }
        }

        /// <summary>
        /// Indexes entities by an ordered set of association members when no single member uniquely identifies the relationship.
        /// </summary>
        private sealed class CompositeAssociationEntityIndex : EntityAssociationIndex
        {
            private readonly CompositeAssociationMemberNames _targetMemberNames;
            private readonly MetaMember[] _targetMembers;
            private readonly Dictionary<AssociationIndexKey, List<Entity>> _entitiesByKey = new(EqualityComparer<AssociationIndexKey>.Default);
            private readonly Dictionary<Entity, AssociationIndexKey> _keysByEntity = new();

            public CompositeAssociationEntityIndex(CompositeAssociationMemberNames memberNames, MetaMember[] members)
            {
                _targetMemberNames = memberNames;
                _targetMembers = members;
            }

            public override void Clear()
            {
                _entitiesByKey.Clear();
                _keysByEntity.Clear();
            }

            public override void Add(Entity entity)
            {
                if (!ShouldIndexEntity(entity))
                {
                    return;
                }

                AddOrUpdateEntity(entity);
            }

            public override void Remove(Entity entity)
            {
                if (_keysByEntity.TryGetValue(entity, out AssociationIndexKey key))
                {
                    RemoveFromBucket(key, entity);
                    _keysByEntity.Remove(entity);
                }
            }

            public override void Update(Entity entity, string propertyName)
            {
                if (propertyName != nameof(Entity.EntityState) && !_targetMemberNames.Contains(propertyName))
                {
                    return;
                }

                if (!ShouldIndexEntity(entity))
                {
                    Remove(entity);
                    return;
                }

                AddOrUpdateEntity(entity);
            }

            public IEnumerable<Entity> Lookup(AssociationIndexKey key)
            {
                if (_entitiesByKey.TryGetValue(key, out List<Entity>? entities))
                {
                    return entities;
                }

                return Array.Empty<Entity>();
            }

            private void AddOrUpdateEntity(Entity entity)
            {
                AssociationIndexKey newKey = CreateKey(entity);
                if (_keysByEntity.TryGetValue(entity, out AssociationIndexKey existingKey))
                {
                    if (existingKey.Equals(newKey))
                    {
                        return;
                    }

                    RemoveFromBucket(existingKey, entity);
                }

                if (!_entitiesByKey.TryGetValue(newKey, out List<Entity>? entities))
                {
                    entities = new List<Entity>();
                    _entitiesByKey.Add(newKey, entities);
                }

                entities.Add(entity);
                _keysByEntity[entity] = newKey;
            }

            private AssociationIndexKey CreateKey(Entity entity)
            {
                object?[] values = new object?[_targetMembers.Length];
                for (int i = 0; i < _targetMembers.Length; i++)
                {
                    values[i] = _targetMembers[i].GetValue(entity);
                }

                return AssociationIndexKey.Create(values);
            }

            private void RemoveFromBucket(AssociationIndexKey key, Entity entity)
            {
                if (!_entitiesByKey.TryGetValue(key, out List<Entity>? entities))
                {
                    return;
                }

                if (entities.Remove(entity) && entities.Count == 0)
                {
                    _entitiesByKey.Remove(key);
                }
            }

            public override bool TryLookup(EntityAssociationAttribute association, Entity sourceEntity, [NotNullWhen(true)] out IEnumerable<Entity>? entities)
            {
                object?[] values = new object?[_targetMembers.Length];
                for (int i = 0; i < _targetMembers.Length; i++)
                {
                    MetaMember? sourceMember = sourceEntity.MetaType[association.ThisKeyMembers[i]];
                    if (sourceMember == null)
                    {
                        entities = null;
                        return false;
                    }

                    values[i] = sourceMember.GetValue(sourceEntity);
                }

                entities = Lookup(AssociationIndexKey.Create(values));
                return true;
            }
        }

        /// <summary>
        /// Selects typed index implementations where possible to avoid object-based key handling during relationship lookup.
        /// </summary>
        private static class SingleValueIndex
        {
            /// <summary>
            /// Chooses a specialized factory for supported member types, falling back to object keys to support all other association members.
            /// </summary>
            /// <param name="member">The target association member to index.</param>
            /// <returns>A factory compatible with <paramref name="member"/>.</returns>
            public static EntityAssociationIndex Create(MetaMember member)
            {
                return (EntityAssociationIndex)KeyAccessors.Create(member, SingleValueIndexFactory.Instance);
            }

            private sealed class SingleValueIndexFactory : IKeyAccessorFactory
            {
                public static SingleValueIndexFactory Instance { get; } = new SingleValueIndexFactory();

                object IKeyAccessorFactory.Create<TKey>(MetaMember member, KeyAccessor<TKey> keyAccessor)
                    => new SingleValueIndex<TKey>(member.Name, keyAccessor);
            }
        }

        /// <summary>
        /// Reads a key value from an entity without boxing.
        /// </summary>
        /// <param name="entity">The entity to read the key from.</param>
        /// <param name="key">When this method returns <c>true</c>, the non-null key value.</param>
        /// <returns><c>true</c> when the entity has a non-null key value; otherwise, <c>false</c>.</returns>
        private delegate bool KeyAccessor<TKey>(Entity entity, [MaybeNullWhen(false)] out TKey key);

        /// <summary>
        /// Creates a result (such as an index) from a strongly typed <see cref="KeyAccessor{TKey}"/>.
        /// </summary>
        private interface IKeyAccessorFactory
        {
            object Create<TKey>(MetaMember member, KeyAccessor<TKey> keyAccessor) where TKey : notnull;
        }

        /// <summary>
        /// Creates <see cref="KeyAccessor{TKey}"/> for members without reflection.
        /// The key type is the property type, except for <see cref="Nullable{T}"/> properties where it is the underlying type
        /// so that nullable foreign keys can be used to lookup non nullable keys.
        /// </summary>
        private static class KeyAccessors
        {
            private static readonly ConcurrentDictionary<MetaMember, Delegate> s_keyAccessors = new();

            /// <summary>
            /// Gets the cached <see cref="KeyAccessor{TKey}"/> for <paramref name="member"/>.
            /// </summary>
            public static Delegate Get(MetaMember member)
                => s_keyAccessors.GetOrAdd(member, static m => (Delegate)Create(m, ReturnKeyAccessor.Instance));

            /// <summary>
            /// Calls <paramref name="factory"/> with a <see cref="KeyAccessor{TKey}"/> for <paramref name="member"/>.
            /// </summary>
            public static object Create(MetaMember member, IKeyAccessorFactory factory)
                => member.Accept(MemberVisitor.Instance, factory);

            private sealed class ReturnKeyAccessor : IKeyAccessorFactory
            {
                public static ReturnKeyAccessor Instance { get; } = new ReturnKeyAccessor();

                object IKeyAccessorFactory.Create<TKey>(MetaMember member, KeyAccessor<TKey> keyAccessor) => keyAccessor;
            }

            private sealed class MemberVisitor : MetaMember.IMetaMemberVisitor<object>
            {
                public static MemberVisitor Instance { get; } = new MemberVisitor();

                public object Visit<TEntity, TProp>(MetaMember<TEntity, TProp> member, object? state)
                {
                    var factory = (IKeyAccessorFactory)state!;
                    Type? underlyingType = Nullable.GetUnderlyingType(typeof(TProp));
                    if (underlyingType is null)
                    {
#pragma warning disable CS8714 // Null values are never returned as keys, the accessor returns false instead
                        return factory.Create<TProp>(member, (Entity entity, [MaybeNullWhen(false)] out TProp key) =>
                        {
                            key = member.GetTypedValue(entity);
                            return key is not null;
                        });
#pragma warning restore CS8714
                    }

                    // Type is nullable
                    if (member.PropertyShape is { } propertyShape)
                    {
                        return propertyShape.PropertyType.Accept(OptionalVisitor<TEntity>.Instance, (member, factory))!;
                    }

                    // Reflection fallback, not AOT safe
                    return typeof(MemberVisitor).GetMethod(nameof(CreateFallbackOptional), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                        .MakeGenericMethod(typeof(TEntity), underlyingType)
                        .Invoke(null, new object?[] { member, factory })!;
                }

                static object CreateFallbackOptional<TEntity, TElement>(MetaMember<TEntity, Nullable<TElement>> member, object? state)
                    where TElement : struct
                {
                    var factory = (IKeyAccessorFactory)state!;

                    return factory.Create<TElement>(member, (Entity entity, [MaybeNullWhen(false)] out TElement key) =>
                    {
                        Nullable<TElement> value = member.GetTypedValue(entity);
                        key = value.GetValueOrDefault();
                        return value.HasValue;
                    });
                }
            }

            private sealed class OptionalVisitor<TEntity> : TypeShapeVisitor
            {
                public static OptionalVisitor<TEntity> Instance { get; } = new OptionalVisitor<TEntity>();

                public override object? VisitOptional<TOptional, TElement>(IOptionalTypeShape<TOptional, TElement> optionalShape, object? state = null)
                {
                    var (member, factory) = ((MetaMember<TEntity, TOptional>, IKeyAccessorFactory))state!;
                    OptionDeconstructor<TOptional, TElement> deconstructor = optionalShape.GetDeconstructor();

#pragma warning disable CS8714 // Null values are never returned as keys, the accessor returns false instead
                    return factory.Create<TElement>(member,
                        (Entity entity, [MaybeNullWhen(false)] out TElement key) => deconstructor(member.GetTypedValue(entity), out key));
#pragma warning restore CS8714
                }
            }
        }

        /// <summary>
        /// Distinguishes a null association key from a populated typed key without requiring nullable dictionary keys.
        /// </summary>
        private readonly struct SingleValueIndexKey<TKey> : IEquatable<SingleValueIndexKey<TKey>> where TKey : notnull
        {
            private SingleValueIndexKey(TKey? value, bool hasValue)
            {
                Value = value;
                HasValue = hasValue;
            }

            public static SingleValueIndexKey<TKey> Null => default;

            public static SingleValueIndexKey<TKey> Create(TKey value)
            {
                return new SingleValueIndexKey<TKey>(value, true);
            }

            public TKey? Value { get; }

            [MemberNotNullWhen(true, nameof(Value))]
            public bool HasValue { get; }

            public bool Equals(SingleValueIndexKey<TKey> other)
            {
                return HasValue == other.HasValue
                    && (!HasValue || EqualityComparer<TKey>.Default.Equals(Value, other.Value!));
            }

            public override bool Equals(object? obj) => obj is SingleValueIndexKey<TKey> other && Equals(other);

            public override int GetHashCode()
            {
                return HasValue ? EqualityComparer<TKey>.Default.GetHashCode(Value) : 0;
            }
        }

        /// <summary>
        /// Preserves member order when identifying composite index definitions, because key order determines association compatibility.
        /// </summary>
        private readonly struct CompositeAssociationMemberNames : IEquatable<CompositeAssociationMemberNames>
        {
            private readonly IReadOnlyList<string> _memberNames;
            private readonly int _hashCode;

            public CompositeAssociationMemberNames(IReadOnlyList<string> memberNames)
            {
                _memberNames = memberNames;

                HashCode hashCode = new HashCode();
                for (int i = 0; i < memberNames.Count; i++)
                {
                    hashCode.Add(memberNames[i], StringComparer.Ordinal);
                }

                _hashCode = hashCode.ToHashCode();
            }

            public bool Contains(string propertyName)
            {
                for (int i = 0; i < _memberNames.Count; i++)
                {
                    if (string.Equals(_memberNames[i], propertyName, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }

                return false;
            }

            public bool Equals(CompositeAssociationMemberNames other)
            {
                if (other._memberNames.Count != _memberNames.Count)
                {
                    return false;
                }

                for (int i = 0; i < _memberNames.Count; i++)
                {
                    if (!string.Equals(_memberNames[i], other._memberNames[i], StringComparison.Ordinal))
                    {
                        return false;
                    }
                }

                return true;
            }

            public override bool Equals(object? obj) => obj is CompositeAssociationMemberNames other && Equals(other);

            public override int GetHashCode() => _hashCode;
        }

        /// <summary>
        /// Represents an ordered composite association key for dictionary indexing.
        /// </summary>
        private readonly struct AssociationIndexKey : IEquatable<AssociationIndexKey>
        {
            private readonly object?[] _values;
            private readonly int _hashCode;

            private AssociationIndexKey(object?[] values)
            {
                _values = values;

                HashCode hashCode = new HashCode();
                hashCode.Add(values.Length);
                for (int i = 0; i < values.Length; i++)
                {
                    hashCode.Add(values[i]);
                }

                _hashCode = hashCode.ToHashCode();
            }

            public static AssociationIndexKey Create(object?[] values)
            {
                return new AssociationIndexKey(values);
            }

            public bool Equals(AssociationIndexKey other)
            {
                if (_values.Length != other._values.Length)
                {
                    return false;
                }

                for (int i = 0; i < _values.Length; i++)
                {
                    if (!Equals(_values[i], other._values[i]))
                    {
                        return false;
                    }
                }

                return true;
            }

            public override bool Equals(object? obj) => obj is AssociationIndexKey other && Equals(other);

            public override int GetHashCode() => _hashCode;
        }

        private sealed class ReferenceEqualityComparer<T> : IEqualityComparer<T> where T : class
        {
            public static ReferenceEqualityComparer<T> Instance { get; } = new();

            private ReferenceEqualityComparer()
            {
            }

            public bool Equals(T? x, T? y) => ReferenceEquals(x, y);

            // Note: RuntimeHelpers.GetHashCode returns a hash code based on the object reference, not the object's contents. This is important for reference equality comparisons.
            public int GetHashCode(T obj) => RuntimeHelpers.GetHashCode(obj!);
        }
    }
}
