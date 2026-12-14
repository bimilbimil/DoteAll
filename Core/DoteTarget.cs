using System;

namespace DoteAll.Core
{
    [Serializable]
    public class DoteTarget
    {
        public string Name { get; set; } = string.Empty;

        // Home world row id; 0 means "any world"
        public uint WorldId { get; set; }

        public string WorldName { get; set; } = string.Empty;

        public bool Enabled { get; set; } = true;

        public DateTime? LastDoted { get; set; }

        public bool AnyWorld() => WorldId == 0;

        public string Label() => AnyWorld() ? Name : $"{Name}@{WorldName}";

        public bool Matches(string name, uint homeWorldId)
        {
            return string.Equals(Name, name, StringComparison.OrdinalIgnoreCase)
                && (AnyWorld() || WorldId == homeWorldId);
        }
    }
}
