using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using Nerdbank.MessagePack;
using OpenRiaServices.Client.Internal;

#nullable enable

namespace OpenRiaServices.Client
{
    /// <summary>
    /// Utility class for methods related to object state management.
    /// </summary>
    internal static class ObjectStateUtility
    {
        // This key cannot collide with a C# property name.
        internal const string UnusedDataStateKey = "$MessagePackUnusedData";

        /// <summary>
        /// Extracts the state of the specified object into a dictionary of name/value
        /// pairs.
        /// </summary>
        /// <param name="o">The object to extract state for.</param>
        /// <returns>The state dictionary.</returns>
        internal static IDictionary<string, object?> ExtractState(object o)
        {
            return ExtractState(o, new HashSet<object>());
        }

        private static Dictionary<string, object?> ExtractState(object o, HashSet<object> visited)
        {
            MetaType metaType = MetaType.GetMetaType(o.GetType());
            Dictionary<string, object?> extractedState = new Dictionary<string, object?>();

            if (!visited.Add(o))
            {
                throw new InvalidOperationException(Resource.CyclicReferenceError);
            }

            foreach (MetaMember metaMember in metaType.DataMembers)
            {
                object? value = metaMember.GetValue(o);

                if (value != null && metaMember.IsComplex && !metaMember.IsCollection)
                {
                    value = ExtractState(value, visited);
                }

                extractedState[metaMember.Name] = value;
            }

            if (o is Entity entity)
                extractedState[UnusedDataStateKey] = entity.UnusedData;
            else if (o is ComplexObject complexObject)
                extractedState[UnusedDataStateKey] = complexObject.UnusedData;

            return extractedState;
        }

        /// <summary>
        /// Applies the specified state to the specified object.
        /// </summary>
        /// <param name="o">The object to apply state to.</param>
        /// <param name="stateToApply">The state dictionary.</param>
        internal static void ApplyState(object o, IDictionary<string, object?> stateToApply)
        {
            ObjectStateUtility.ApplyState(o, stateToApply, null, LoadBehavior.RefreshCurrent);
        }

        /// <summary>
        /// Applies the specified state to the specified object taking the specified LoadBehavior into account.
        /// </summary>
        /// <param name="o">The object to apply state to.</param>
        /// <param name="stateToApply">The state dictionary.</param>
        /// <param name="originalState">The original state map for the modified object.</param>
        /// <param name="loadBehavior">The LoadBehavior to govern property merge behavior.</param>
        internal static void ApplyState(object o, IDictionary<string, object?> stateToApply, IDictionary<string, object?>? originalState, LoadBehavior loadBehavior)
        {
            if (loadBehavior == LoadBehavior.KeepCurrent)
            {
                return;
            }

            MetaType metaType = MetaType.GetMetaType(o.GetType());

            bool isMerging = (o is Entity entity) ? entity.IsMergingState : (o is ComplexObject co) && co.IsMergingState; 

            foreach (MetaMember metaMember in metaType.DataMembers)
            {
                object? newValue;

                if ((isMerging && metaMember.IsMergable || !isMerging) && stateToApply.TryGetValue(metaMember.Name, out newValue))
                {
                    if (newValue != null && metaMember.IsComplex && !metaMember.IsCollection)
                    {
                        object? currValue = metaMember.GetValue(o);
                        IDictionary<string, object?> newValueState = (IDictionary<string, object?>)newValue;
                        if (currValue != null)
                        {
                            // if the current and new values are both non-null, we have to do a merge
                            object? complexTypeOriginalValues = null;
                            if (originalState != null)
                            {
                                originalState.TryGetValue(metaMember.Name, out complexTypeOriginalValues);
                            }
                            ApplyState(currValue, newValueState, (IDictionary<string, object?>?)complexTypeOriginalValues, loadBehavior);
                        }
                        else
                        {
                            // We do this lazy to avoid rehydrating the instance if we don't have to
                            Lazy<object> lazy = new Lazy<object>(
                                delegate
                                {
                                    // Rehydrate an instance from the state dictionary.
                                    object newInstance = Activator.CreateInstance(metaMember.PropertyType)!;
                                    ApplyState(newInstance, newValueState);
                                    return newInstance;
                                });
                            ApplyValue(o, lazy, metaMember, originalState, loadBehavior);
                        }
                    }
                    else
                    {
                        ApplyValue(o, newValue, metaMember, originalState, loadBehavior);
                    }
                }
            }  // end foreach 

            if (stateToApply.TryGetValue(UnusedDataStateKey, out object? unusedData))
            {
                if (o is Entity targetEntity)
                    targetEntity.UnusedData = (UnusedDataPacket?)unusedData;
                else if (o is ComplexObject targetComplexObject)
                    targetComplexObject.UnusedData = (UnusedDataPacket?)unusedData;
            }
        }

        /// <summary>
        /// Copies the state of <paramref name="source"/> to <paramref name="target"/> taking the specified LoadBehavior into account.
        /// The result is the same as <c>ApplyState(target, ExtractState(source), originalState, loadBehavior)</c>
        /// but without allocating state dictionaries or boxing values when both objects have the same type.
        /// </summary>
        /// <param name="source">The object to copy state from.</param>
        /// <param name="target">The object to copy state to.</param>
        /// <param name="originalState">The original state map for the modified target object.</param>
        /// <param name="loadBehavior">The LoadBehavior to govern property merge behavior.</param>
        internal static void CopyState(object source, object target, IDictionary<string, object?>? originalState, LoadBehavior loadBehavior)
        {
            if (loadBehavior == LoadBehavior.KeepCurrent)
            {
                return;
            }

            // Validate the whole source graph before changing target, so that a cyclic graph
            // leaves target unchanged (same as when ExtractState throws before ApplyState)
            if (MetaType.GetMetaType(source.GetType()).HasComplexMembers)
            {
                ThrowIfCyclicReference(source, new HashSet<object>());
            }

            CopyStateCore(source, target, originalState, loadBehavior);
        }

        /// <summary>
        /// Throws if the graph of complex objects reachable from <paramref name="o"/> visits any object twice,
        /// using the same rules as <see cref="ExtractState(object)"/>.
        /// </summary>
        private static void ThrowIfCyclicReference(object o, HashSet<object> visited)
        {
            if (!visited.Add(o))
            {
                throw new InvalidOperationException(Resource.CyclicReferenceError);
            }

            MetaType metaType = MetaType.GetMetaType(o.GetType());
            if (!metaType.HasComplexMembers)
            {
                return;
            }

            foreach (MetaMember metaMember in metaType.DataMembers)
            {
                if (metaMember.IsComplex && !metaMember.IsCollection
                    && metaMember.GetValue(o) is { } value)
                {
                    ThrowIfCyclicReference(value, visited);
                }
            }
        }

        private static void CopyStateCore(object source, object target, IDictionary<string, object?>? originalState, LoadBehavior loadBehavior)
        {
            Type type = target.GetType();
            if (source.GetType() != type)
            {
                // Members are matched by name, so fall back to the state dictionary for different types
                ApplyState(target, ExtractState(source), originalState, loadBehavior);
                return;
            }

            MetaType metaType = MetaType.GetMetaType(type);

            bool isMerging = (target is Entity entity) ? entity.IsMergingState : (target is ComplexObject co) && co.IsMergingState;

            foreach (MetaMember metaMember in metaType.DataMembers)
            {
                if (isMerging && !metaMember.IsMergable)
                {
                    continue;
                }

                object? sourceValue;
                if (metaMember.IsComplex && !metaMember.IsCollection
                    && (sourceValue = metaMember.GetValue(source)) != null)
                {
                    object? currValue = metaMember.GetValue(target);
                    if (currValue != null)
                    {
                        // if the current and new values are both non-null, we have to do a merge
                        object? complexTypeOriginalValues = null;
                        originalState?.TryGetValue(metaMember.Name, out complexTypeOriginalValues);
                        CopyStateCore(sourceValue, currValue, (IDictionary<string, object?>?)complexTypeOriginalValues, loadBehavior);
                    }
                    else if (ShouldApplyValue(target, metaMember, originalState, loadBehavior))
                    {
                        object newInstance = Activator.CreateInstance(metaMember.PropertyType)!;
                        CopyStateCore(sourceValue, newInstance, null, LoadBehavior.RefreshCurrent);
                        metaMember.SetValue(target, newInstance);
                    }
                }
                else if (ShouldApplyValue(target, metaMember, originalState, loadBehavior))
                {
                    metaMember.CopyValue(source, target);
                }
            }

            if (source is Entity sourceEntity)
                ((Entity)target).UnusedData = sourceEntity.UnusedData;
            else if (source is ComplexObject sourceComplexObject)
                ((ComplexObject)target).UnusedData = sourceComplexObject.UnusedData;
        }

        /// <summary>
        /// Determines if a value should be applied to the member, based on <paramref name="loadBehavior"/>.
        /// </summary>
        private static bool ShouldApplyValue(object o, MetaMember member, IDictionary<string, object?>? originalState, LoadBehavior loadBehavior)
        {
            return loadBehavior == LoadBehavior.RefreshCurrent
                || (loadBehavior == LoadBehavior.MergeIntoCurrent && !PropertyHasChanged(o, originalState, member));
        }

        /// <summary>
        /// Method used to apply a value taking the specified LoadBehavior into account.
        /// </summary>
        /// <param name="o">The target object</param>
        /// <param name="value">The value to apply</param>
        /// <param name="member">The property to apply the value to</param>
        /// <param name="originalState">The original state map for the object</param>
        /// <param name="loadBehavior">The LoadBehavior to govern property merge behavior.</param>
        private static void ApplyValue(object o, object? value, MetaMember member, IDictionary<string, object?>? originalState, LoadBehavior loadBehavior)
        {
            if (loadBehavior == LoadBehavior.KeepCurrent)
            {
                return;
            }

            Lazy<object>? lazyValue = value as Lazy<object>;
            if (loadBehavior == LoadBehavior.RefreshCurrent)
            {
                // overwrite value with the new value
                if (lazyValue != null)
                {
                    value = lazyValue.Value;
                }
                member.SetValue(o, value);
            }
            else if (loadBehavior == LoadBehavior.MergeIntoCurrent)
            {
                if (!PropertyHasChanged(o, originalState, member))
                {
                    // set the value only if our value hasn't been modified
                    if (lazyValue != null)
                    {
                        value = lazyValue.Value;
                    }
                    member.SetValue(o, value);
                }
            }
        }

        /// <summary>
        /// Determines whether the specified property has changed value.
        /// </summary>
        /// <param name="o">The parent of the property.</param>
        /// <param name="originalValues">The original values for the modified parent instance.</param>
        /// <param name="member">The property to check.</param>
        /// <returns>True if the property has changed, false otherwise.</returns>
        internal static bool PropertyHasChanged(object o, IDictionary<string, object?>? originalValues, MetaMember member)
        {
            if (originalValues == null)
            {
                return false;
            }

            object? currentValue = member.GetValue(o);
            object? originalValue;

            if (!originalValues.TryGetValue(member.Name, out originalValue))
            {
                throw new InvalidOperationException(
                    string.Format(CultureInfo.CurrentCulture, Resource.Entity_Property_NotChangeTracked, member.Name, o.GetType()));
            }

            if (!object.Equals(currentValue, originalValue))
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// For the specified Type and original state map, this method returns a state map containing
        /// only values that should be roundtripped (based on RoundtripOriginal member attribution).
        /// </summary>
        /// <param name="type">The Type the state map is for.</param>
        /// <param name="state">The original state map.</param>
        /// <returns>The state map containing only values that should be rountripped.</returns>
        internal static IDictionary<string, object?> ExtractRoundtripState(Type type, IDictionary<string, object?> state)
        {
            MetaType metaType = MetaType.GetMetaType(type);
            Dictionary<string, object?> resultRoundtripState = new Dictionary<string, object?>();

            // We always include UnusedData state in the roundtrip state even if we don't know if it should be roundtripped or not.
            // If we wanted to be more strict: We can check for RoundtripOriginalAttribute on type,
            // but would also need to include it if we are in a recursive call for a complex type that is a property of a roundtrip type.
            if (state.TryGetValue(UnusedDataStateKey, out object? unusedData))
            {
                resultRoundtripState[UnusedDataStateKey] = unusedData;
            }

            foreach (MetaMember metaMember in metaType.DataMembers)
            {
                if (!metaMember.IsRoundtripMember)
                {
                    // only copy RTO state
                    continue;
                }

                if (!metaMember.IsComplex)
                {
                    // for simple members, just copy the state over directly
                    resultRoundtripState.Add(metaMember.Name, state[metaMember.Name]);
                }
                else
                {
                    // if the member is complex we need to preprocess and apply values recursively
                    if (!metaMember.IsCollection)
                    {
                        IDictionary<string, object?>? originalState = (IDictionary<string, object?>?)state[metaMember.Name];
                        if (originalState != null)
                        {
                            IDictionary<string, object?> roundtripState = ExtractRoundtripState(metaMember.PropertyType, originalState);
                            resultRoundtripState.Add(metaMember.Name, roundtripState);
                        }
                    }
                    else
                    {
                        IEnumerable? originalCollection = (IEnumerable?)state[metaMember.Name];
                        if (originalCollection != null)
                        {
                            Type elementType = TypeUtility.GetElementType(metaMember.PropertyType);
                            IList newCollection = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType))!;

                            // Create a copy collection and copy elements recursively. Since Entity Extract/Apply state isn't
                            // deep through complex type collections, we have to recursively do the RTO filtering here.
                            foreach (object element in originalCollection)
                            {
                                IDictionary<string, object?> originalState = ObjectStateUtility.ExtractState(element);
                                if (originalState != null)
                                {
                                    IDictionary<string, object?> roundtripState = ExtractRoundtripState(elementType, originalState);
                                    object newInstance = Activator.CreateInstance(elementType)!;
                                    ObjectStateUtility.ApplyState(newInstance, roundtripState);
                                    newCollection.Add(newInstance);
                                }
                            }

                            resultRoundtripState.Add(metaMember.Name, newCollection);
                        }
                    }
                }
            }

            return resultRoundtripState;
        }
    }
}
