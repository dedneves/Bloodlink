using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
namespace ULTRAKILL.Bloodlink.Replays
{
    // Cached contracts serialize DTO fields without walking Unity's computed
    // Vector/Quaternion properties (normalized, inverse, etc.).
    internal static class ReplayJson
    {
        private sealed class FieldsResolver : DefaultContractResolver
        {
            protected override IList<JsonProperty> CreateProperties(Type type,MemberSerialization mode)
            {
                if(type.FullName=="UnityEngine.BoneWeight")return type.GetProperties(BindingFlags.Instance|BindingFlags.Public).Where(p=>p.CanRead&&p.CanWrite).Select(p=>base.CreateProperty(p,MemberSerialization.OptOut)).ToList();
                return type.GetFields(BindingFlags.Instance|BindingFlags.Public).Where(f=>!f.IsStatic&&!f.IsDefined(typeof(NonSerializedAttribute),false)).Select(f=>base.CreateProperty(f,MemberSerialization.Fields)).ToList();
            }
        }
        private static readonly JsonSerializerSettings Settings = new JsonSerializerSettings
        {
            ContractResolver=new FieldsResolver(),TypeNameHandling=TypeNameHandling.None,MaxDepth=64,
            ObjectCreationHandling=ObjectCreationHandling.Replace,FloatParseHandling=FloatParseHandling.Double,
            ReferenceLoopHandling=ReferenceLoopHandling.Error
        };
        internal static string ToJson(object value,bool pretty=false)=>JsonConvert.SerializeObject(value,pretty?Formatting.Indented:Formatting.None,Settings);
        internal static T FromJson<T>(string json)=>JsonConvert.DeserializeObject<T>(json,Settings);
    }
}
