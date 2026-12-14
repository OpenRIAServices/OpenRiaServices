using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using OpenRiaServices.Client.Internal;
using PolyType;
using PolyType.ReflectionProvider;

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
        public void TypedMembersUsePropertyShape()
        {
            var metaType = new MetaType(typeof(KeyEntity), ReflectionTypeShapeProvider.Default);
            var entity = new KeyEntity { Id = 3 };

            var id = (MetaMember<KeyEntity, int>)metaType[nameof(KeyEntity.Id)];
            Assert.IsNotNull(id.PropertyShape);
            Assert.AreEqual(3, id.GetTypedValue(entity));
            id.SetTypedValue(entity, 4);
            Assert.AreEqual(4, entity.Id);

            var parentId = (MetaMember<KeyEntity, int?>)metaType[nameof(KeyEntity.ParentId)];
            Assert.IsNull(parentId.GetTypedValue(entity));
            parentId.SetValue(entity, 5);
            Assert.AreEqual(5, entity.ParentId);
        }

        /// <summary>
        /// Members without a property shape use reflection, whether or not a type shape provider is available.
        /// </summary>
        [TestMethod]
        public void TypedMembersWithoutPropertyShape()
        {
            AssertTypedMembersWithoutPropertyShape(typeShapeProvider: null, expectDataMemberShape: false);
            AssertTypedMembersWithoutPropertyShape(ReflectionTypeShapeProvider.Default, expectDataMemberShape: true);
        }

        private static void AssertTypedMembersWithoutPropertyShape(ITypeShapeProvider? typeShapeProvider, bool expectDataMemberShape)
        {
            var metaType = new MetaType(typeof(DataContractEntity), typeShapeProvider);
            var entity = new DataContractEntity { Id = 3, NotDataMember = "value" };

            var idMember = (MetaMember<DataContractEntity, int>)metaType[nameof(DataContractEntity.Id)];
            Assert.AreEqual(expectDataMemberShape, idMember.PropertyShape is not null);
            Assert.AreEqual(3, idMember.GetTypedValue(entity));
            idMember.SetTypedValue(entity, 4);
            Assert.AreEqual(4, entity.Id);

            var member = (MetaMember<DataContractEntity, string>)metaType[nameof(DataContractEntity.NotDataMember)];
            Assert.IsNull(member.PropertyShape);
            Assert.IsFalse(member.IsDataMember);
            Assert.AreEqual("value", member.GetTypedValue(entity));
            member.SetTypedValue(entity, "new");
            Assert.AreEqual("new", entity.NotDataMember);
        }

        public class KeyEntity : Entity
        {
            [System.ComponentModel.DataAnnotations.Key]
            public int Id { get; set; }

            public int? ParentId { get; set; }

            public string Name { get; set; }
        }

        [DataContract]
        public class DataContractEntity : Entity
        {
            [DataMember]
            [System.ComponentModel.DataAnnotations.Key]
            public int Id { get; set; }

            public string NotDataMember { get; set; }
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
