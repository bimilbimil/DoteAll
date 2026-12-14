using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using DoteAll.Core;
using Lumina.Excel.Sheets;

namespace DoteAll.Services
{
    public readonly record struct NearbyMatch(DoteTarget Entry, ulong GameObjectId, float Distance);

    public enum AddOutcome { Added, Updated, AlreadyListed }

    // Owns the saved dote list: adding/removing entries, parsing "First Last@World", and tracking who is nearby.
    public sealed class DoteList
    {
        private readonly Configuration _config;
        private readonly IObjectTable _objectTable;
        private readonly Dictionary<string, (uint Id, string Name)> _worlds = new(StringComparer.OrdinalIgnoreCase);

        private Dictionary<DoteTarget, NearbyMatch> _nearby = new();

        public DoteList(Configuration config, IObjectTable objectTable, IDataManager dataManager)
        {
            _config = config;
            _objectTable = objectTable;

            foreach (var world in dataManager.GetExcelSheet<World>())
            {
                if (!world.IsPublic) continue;
                var name = world.Name.ExtractText();
                if (!string.IsNullOrEmpty(name))
                    _worlds[name] = (world.RowId, name);
            }
        }

        public List<DoteTarget> Targets => _config.Targets;

        // List entries currently in the object table, keyed by entry. Refreshed from the framework thread.
        public IReadOnlyDictionary<DoteTarget, NearbyMatch> Nearby => _nearby;

        public List<NearbyMatch> NearbyEnabled() => _nearby.Values.Where(m => m.Entry.Enabled).ToList();

        public DoteTarget FindMatch(string name, uint homeWorldId) =>
            _config.Targets.FirstOrDefault(t => t.Matches(name, homeWorldId));

        public bool TryResolveWorld(string text, out uint worldId, out string worldName)
        {
            worldId = 0;
            worldName = string.Empty;
            if (!_worlds.TryGetValue(text.Trim(), out var world)) return false;
            (worldId, worldName) = world;
            return true;
        }

        public AddOutcome Add(string name, uint worldId, string worldName, out DoteTarget entry)
        {
            var sameName = _config.Targets
                .Where(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
                .ToList();

            // Same world, or adding "any world" when they're already listed with a specific one
            entry = sameName.FirstOrDefault(t => t.WorldId == worldId || (worldId == 0 && !t.AnyWorld()));
            if (entry != null) return AddOutcome.AlreadyListed;

            // A world-less entry gets pinned to a world once we learn it
            entry = sameName.FirstOrDefault(t => t.AnyWorld());
            if (entry != null && worldId != 0)
            {
                entry.WorldId = worldId;
                entry.WorldName = worldName;
                _config.Save();
                return AddOutcome.Updated;
            }

            entry = new DoteTarget { Name = name, WorldId = worldId, WorldName = worldName };
            _config.Targets.Add(entry);
            _config.Save();
            return AddOutcome.Added;
        }

        public bool Remove(DoteTarget entry)
        {
            if (!_config.Targets.Remove(entry)) return false;
            _nearby.Remove(entry);
            _config.Save();
            return true;
        }

        // Accepts "First Last", "First Last@World", "First Last @ World" or "First Last World".
        public static bool TryParse(string input, out string name, out string world)
        {
            name = string.Empty;
            world = string.Empty;
            if (string.IsNullOrWhiteSpace(input)) return false;

            var namePart = input.Trim();
            var at = namePart.LastIndexOf('@');
            if (at >= 0)
            {
                world = namePart[(at + 1)..].Trim();
                namePart = namePart[..at];
            }

            var parts = namePart.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (at < 0 && parts.Length == 3)
            {
                world = parts[2];
                parts = parts[..2];
            }

            if (parts.Length != 2 || !parts.All(IsValidNamePart)) return false;
            if (at >= 0 && world.Length == 0) return false;

            name = $"{Capitalize(parts[0])} {Capitalize(parts[1])}";
            return true;
        }

        private static bool IsValidNamePart(string part) =>
            part.Length is >= 1 and <= 15 && part.All(c => char.IsLetter(c) || c == '\'' || c == '-');

        private static string Capitalize(string part) => char.ToUpperInvariant(part[0]) + part[1..];

        public void RefreshNearby()
        {
            var result = new Dictionary<DoteTarget, NearbyMatch>();
            var local = _objectTable.LocalPlayer;
            var renamed = false;

            if (local != null && _config.Targets.Count > 0)
            {
                foreach (var obj in _objectTable.PlayerObjects)
                {
                    if (obj is not IPlayerCharacter pc || pc.GameObjectId == local.GameObjectId) continue;

                    var name = pc.Name.ToString();
                    var homeWorld = pc.HomeWorld.RowId;
                    foreach (var entry in _config.Targets)
                    {
                        if (result.ContainsKey(entry) || !entry.Matches(name, homeWorld)) continue;

                        // Adopt the game's exact capitalisation for names typed by hand
                        if (!string.Equals(entry.Name, name, StringComparison.Ordinal))
                        {
                            entry.Name = name;
                            renamed = true;
                        }

                        result[entry] = new NearbyMatch(entry, pc.GameObjectId, Vector3.Distance(local.Position, pc.Position));
                    }
                }
            }

            _nearby = result;
            if (renamed) _config.Save();
        }
    }
}
