using System;
using System.Collections.Generic;
using Dalamud.Configuration;
using Dalamud.Plugin;

namespace DoteAll.Core
{
    [Serializable]
    public class Configuration : IPluginConfiguration
    {
        public int Version { get; set; } = 1;

        public List<DoteTarget> Targets { get; set; } = new();

        // Seconds to wait after each dote before moving on to the next person
        public float DelaySeconds { get; set; } = 2.5f;

        // Play the animation without the "You dote on X" log message (/dote motion)
        public bool MotionOnly { get; set; } = false;

        // Put your original target back once the run is finished
        public bool RestoreTarget { get; set; } = true;

        public bool ShowContextMenu { get; set; } = true;

        // Server info bar entry showing how many list members are nearby (click to dote them all)
        public bool ShowDtrEntry { get; set; } = true;

        [NonSerialized]
        public IDalamudPluginInterface PluginInterface;

        public void Initialize(IDalamudPluginInterface pluginInterface)
        {
            PluginInterface = pluginInterface;
        }

        public void Save()
        {
            PluginInterface?.SavePluginConfig(this);
        }
    }
}
