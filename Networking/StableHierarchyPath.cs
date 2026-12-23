using System;
using System.Collections.Generic;
using System.Globalization;

namespace ULTRAKILL.Bloodlink.Networking
{
    internal static class StableHierarchyPath
    {
        public static string EncodeSegment(string objectName, int sameNameOrdinal)
        {
            if (objectName == null) throw new ArgumentNullException(nameof(objectName));
            if (sameNameOrdinal < 0) throw new ArgumentOutOfRangeException(nameof(sameNameOrdinal));
            var escaped = objectName.Replace("%", "%25").Replace("/", "%2F").Replace(":", "%3A");
            return sameNameOrdinal.ToString(CultureInfo.InvariantCulture) + ":" + escaped;
        }

        public static bool TryDecodeSegment(string segment, out string objectName, out int sameNameOrdinal)
        {
            objectName = null;
            sameNameOrdinal = 0;
            if (string.IsNullOrEmpty(segment)) return false;
            var separator = segment.IndexOf(':');
            if (separator <= 0 || !int.TryParse(segment.Substring(0, separator), NumberStyles.None,
                CultureInfo.InvariantCulture, out sameNameOrdinal) || sameNameOrdinal < 0) return false;
            var escaped = segment.Substring(separator + 1);
            objectName = escaped.Replace("%3A", ":").Replace("%2F", "/").Replace("%25", "%");
            return objectName.Length > 0;
        }

        // Rooms restored by a CheckPoint are clones. SceneObjectIdentity gives them the
        // template's path plus this virtual segment, on every peer. It is an address
        // like any other: codecs that accepted only "ordinal:name" segments silently
        // dropped arenas, waves, mechanisms, secrets and bonuses of every restored room.
        internal const string CheckpointLivePrefix = "@bloodlink-checkpoint-live[";

        public static string EncodeCheckpointLiveSegment(uint checkpointKey, int roomIndex)
        {
            if (roomIndex < 0) throw new ArgumentOutOfRangeException(nameof(roomIndex));
            return CheckpointLivePrefix + checkpointKey.ToString("X8", CultureInfo.InvariantCulture) + ":" +
                roomIndex.ToString(CultureInfo.InvariantCulture) + "]";
        }

        public static bool IsCheckpointLiveSegment(string segment)
        {
            if (segment == null || !segment.StartsWith(CheckpointLivePrefix, StringComparison.Ordinal) || segment[segment.Length - 1] != ']') return false;
            int start = CheckpointLivePrefix.Length, colon = start + 8;
            if (segment.Length < colon + 3 || segment[colon] != ':') return false;
            for (int i = start; i < colon; i++)
                if (!(segment[i] >= '0' && segment[i] <= '9' || segment[i] >= 'A' && segment[i] <= 'F')) return false;
            int digits = segment.Length - 1 - (colon + 1);
            if (digits < 1 || digits > 5) return false;
            for (int i = colon + 1; i < segment.Length - 1; i++) if (segment[i] < '0' || segment[i] > '9') return false;
            return true;
        }

        // The single definition of an addressable object path, shared by every codec.
        public static bool IsAddressablePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            bool first = true;
            foreach (var segment in path.Split('/'))
            {
                if (!TryDecodeSegment(segment, out _, out _) && (first || !IsCheckpointLiveSegment(segment))) return false;
                first = false;
            }
            return true;
        }

        public static int GetSameNameOrdinal(IList<string> siblingNames, int absoluteIndex)
        {
            if (siblingNames == null || absoluteIndex < 0 || absoluteIndex >= siblingNames.Count) return -1;
            var name = siblingNames[absoluteIndex];
            var ordinal = 0;
            for (var i = 0; i < absoluteIndex; i++)
                if (string.Equals(siblingNames[i], name, StringComparison.Ordinal)) ordinal++;
            return ordinal;
        }

        public static int FindAbsoluteIndex(IList<string> siblingNames, string objectName, int sameNameOrdinal)
        {
            if (siblingNames == null || string.IsNullOrEmpty(objectName) || sameNameOrdinal < 0) return -1;
            var ordinal = 0;
            for (var i = 0; i < siblingNames.Count; i++)
            {
                if (!string.Equals(siblingNames[i], objectName, StringComparison.Ordinal)) continue;
                if (ordinal == sameNameOrdinal) return i;
                ordinal++;
            }
            return -1;
        }
    }
}
