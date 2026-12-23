using System;
using System.Collections.Generic;
using System.Linq;
namespace ULTRAKILL.Bloodlink.Replays
{
    internal sealed class ReplaySnapshotMap<T>
    {
        private readonly Func<T,string> key;
        private readonly Dictionary<string,T> values=new Dictionary<string,T>(StringComparer.Ordinal);
        internal ReplaySnapshotMap(Func<T,string> key){this.key=key??throw new ArgumentNullException(nameof(key));}
        internal void Apply(IEnumerable<T> changes,bool full)
        {
            if(full)values.Clear();if(changes==null)return;
            foreach(var value in changes){string identity=key(value);if(string.IsNullOrEmpty(identity))throw new ArgumentException("Replay object identity is missing.");values[identity]=value;}
        }
        internal T[] Snapshot()=>values.Values.ToArray();
    }
}
