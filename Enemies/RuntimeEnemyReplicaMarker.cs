using System;
using UnityEngine;

namespace ULTRAKILL.Bloodlink.Enemies
{
    // The nonserialized instance token deliberately does not survive native
    // checkpoint template cloning. Only the factory-created object is owned.
    internal sealed class RuntimeEnemyReplicaMarker : MonoBehaviour
    {
        [NonSerialized] private int factoryInstanceId;
        internal void MarkCreated() => factoryInstanceId = gameObject.GetInstanceID();
        internal bool IsFactoryInstance => factoryInstanceId != 0 && factoryInstanceId == gameObject.GetInstanceID();
    }
}
