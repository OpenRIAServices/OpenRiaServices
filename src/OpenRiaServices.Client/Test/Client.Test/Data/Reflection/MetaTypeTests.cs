using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenRiaServices.Client.Internal;

namespace OpenRiaServices.Client.Test.Reflection
{
    [TestClass]
    public class MetaTypeTests
    {
        [TestMethod]
        public void ShouldIgnorePropertiesWithIgnoreDataMember()
        {
            var metaType = MetaType.GetMetaType(typeof(EntityWithIgnoreProperty));
            var entity = new EntityWithIgnoreProperty()
            {
                Id = 1,
                IgnoredProperty = "ignored",
            };

            Assert.HasCount(1, metaType.DataMembers, "DataMembers should not include ignored members");
            Assert.AreEqual(nameof(EntityWithIgnoreProperty.Id), metaType.DataMembers.First().Name);

            var state = ObjectStateUtility.ExtractState(entity);
            Assert.HasCount(2, state, "Extract state should only include non ignored properties");
            Assert.Contains("Id", state.Keys);
            Assert.Contains(ObjectStateUtility.UnusedDataStateKey, state.Keys);

            ObjectStateUtility.ApplyState(entity, new Dictionary<string, object>
            {
                { nameof(EntityWithIgnoreProperty.Id), (object)2},
                { nameof(EntityWithIgnoreProperty.IgnoredProperty), null},
            });
            Assert.AreEqual(2, entity.Id, "ApplyState should not change ignored properties");
            Assert.IsNotNull(entity.IgnoredProperty, "ApplyState should not change ignored properties");
        }

        [TestMethod]
        public void CopyValueUsingTypeShapeProvider()
        {
            var previous = MetaType.TypeShapeProvider;
            try
            {
                MetaType.TypeShapeProvider = PolyType.ReflectionProvider.ReflectionTypeShapeProvider.Default;
                var metaType = MetaType.GetMetaType(typeof(CopyEntity));
                var source = new CopyEntity { Id = 5, Name = "name" };
                var target = new CopyEntity();

                metaType[nameof(CopyEntity.Id)].CopyValue(source, target);
                metaType[nameof(CopyEntity.Name)].CopyValue(source, target);

                Assert.AreEqual(5, target.Id);
                Assert.AreEqual("name", target.Name);
            }
            finally
            {
                MetaType.TypeShapeProvider = previous;
            }
        }

        [TestMethod]
        public void TypedMembersWithoutTypeShapeProvider()
        {
            VerifyTypedMembers(MetaType.GetMetaType(typeof(KeyEntity)));
        }

        [TestMethod]
        public void TypedMembersUsingTypeShapeProvider()
        {
            var previous = MetaType.TypeShapeProvider;
            try
            {
                MetaType.TypeShapeProvider = PolyType.ReflectionProvider.ReflectionTypeShapeProvider.Default;
                VerifyTypedMembers(MetaType.GetMetaType(typeof(KeyEntityWithShape)));
            }
            finally
            {
                MetaType.TypeShapeProvider = previous;
            }
        }

        private static void VerifyTypedMembers(MetaType metaType)
        {
            var entity = (KeyEntity)Activator.CreateInstance(metaType.Type);
            entity.Id = 3;

            var id = metaType[nameof(KeyEntity.Id)];
            Assert.IsInstanceOfType<MetaMember.IValueAccessor<int>>(id.GetValueAccessor());
            Assert.AreSame<object>(id, id.GetValueAccessor(), "Non nullable members are their own accessor");

            // Nullable members are accessed using the underlying type, so they can be used to lookup non nullable keys
            var parentId = metaType[nameof(KeyEntity.ParentId)];
            var parentIdAccessor = (MetaMember.IValueAccessor<int>)parentId.GetValueAccessor();
            Assert.IsFalse(parentIdAccessor.TryGetValue(entity, out _));
            parentId.SetValue(entity, 5);
            Assert.IsTrue(parentIdAccessor.TryGetValue(entity, out int parentIdValue));
            Assert.AreEqual(5, parentIdValue);

            var name = (MetaMember.IValueAccessor<string>)metaType[nameof(KeyEntity.Name)].GetValueAccessor();
            Assert.IsFalse(name.TryGetValue(entity, out _));
            entity.Name = "name";
            Assert.IsTrue(name.TryGetValue(entity, out string nameValue));
            Assert.AreEqual("name", nameValue);

            Assert.AreEqual(3, id.GetValue(entity));
        }

        public class KeyEntity : Entity
        {
            [System.ComponentModel.DataAnnotations.Key]
            public int Id { get; set; }

            public int? ParentId { get; set; }

            public string Name { get; set; }
        }

        public class KeyEntityWithShape : KeyEntity
        {
        }

        [DataContract]
        public class CopyEntity : Entity
        {
            [DataMember]
            public int Id { get; set; }

            [DataMember]
            public string Name { get; set; }
        }

        public class EntityWithIgnoreProperty : Entity
        {
            public int Id { get; set; }

            [IgnoreDataMember]
            public string IgnoredProperty { get; set; }

            [IgnoreDataMember]
            public string ThrowingProperty { get => throw new NotImplementedException(); set => throw new NotImplementedException(); }
        }
    }
}
