using System;
using System.Linq;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using DoteAll.Core;
using DoteAll.Services;
using DoteAll.UI;

namespace DoteAll
{
    public sealed class DoteAllPlugin : IDalamudPlugin
    {
        public string Name => "Dote All";
        public const string ChatTag = "DoteAll";
        private const string CommandName = "/doteall";
        private const string HelpText = "Dote on everyone from your list who is nearby.\n"
            + "/doteall add [First Last@World] → Add a character (no name = your current target, \"focus\" = focus target)\n"
            + "/doteall remove First Last[@World] → Remove a character\n"
            + "/doteall list → Show your list in chat\n"
            + "/doteall stop → Stop doting\n"
            + "/doteall config → Open the Dote All window";
        private static readonly TimeSpan NearbyRefreshInterval = TimeSpan.FromMilliseconds(500);

        // Context menus that carry a real player name + home world
        private static readonly string[] ContextMenuAddons =
        {
            "ChatLog", "PartyMemberList", "_PartyList", "FriendList", "SocialList", "ContactList",
            "LinkShell", "CrossWorldLinkshell", "FreeCompany", "ContentMemberList", "BeginnerChatList",
        };

        private readonly IDalamudPluginInterface _pluginInterface;
        private readonly ICommandManager _commandManager;
        private readonly IChatGui _chat;
        private readonly IObjectTable _objectTable;
        private readonly IFramework _framework;
        private readonly IContextMenu _contextMenu;

        public Configuration Configuration { get; }
        public DoteList List { get; }
        public DoteRunner Runner { get; }
        public ITargetManager TargetManager { get; }

        private readonly MainWindow _mainWindow;
        private readonly WindowSystem _windowSystem = new("DoteAll");
        private readonly IDtrBarEntry _dtrEntry;
        private string _dtrText;
        private string _dtrTooltip;
        private DateTime _nextNearbyRefresh = DateTime.MinValue;

        public DoteAllPlugin(
            IDalamudPluginInterface pluginInterface,
            ICommandManager commandManager,
            IPluginLog pluginLog,
            IChatGui chatGui,
            IObjectTable objectTable,
            ITargetManager targetManager,
            IFramework framework,
            ICondition condition,
            IClientState clientState,
            IDataManager dataManager,
            IContextMenu contextMenu,
            IDtrBar dtrBar)
        {
            _pluginInterface = pluginInterface;
            _commandManager = commandManager;
            _chat = chatGui;
            _objectTable = objectTable;
            _framework = framework;
            _contextMenu = contextMenu;
            TargetManager = targetManager;

            Configuration = pluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
            Configuration.Initialize(pluginInterface);

            List = new DoteList(Configuration, objectTable, dataManager);
            Runner = new DoteRunner(Configuration, framework, objectTable, targetManager, condition, clientState, dataManager, chatGui, pluginLog);

            _mainWindow = new MainWindow(this);
            _windowSystem.AddWindow(_mainWindow);

            commandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
            {
                HelpMessage = HelpText,
            });

            _dtrEntry = dtrBar.Get("Dote All");
            _dtrEntry.Shown = false;
            _dtrEntry.OnClick = _ => DoteAllNearby();

            _framework.Update += OnFrameworkUpdate;
            _contextMenu.OnMenuOpened += OnMenuOpened;
            pluginInterface.UiBuilder.Draw += DrawUi;
            pluginInterface.UiBuilder.OpenMainUi += OpenMainUi;
            pluginInterface.UiBuilder.OpenConfigUi += OpenMainUi;
        }

        public void Dispose()
        {
            _pluginInterface.UiBuilder.Draw -= DrawUi;
            _pluginInterface.UiBuilder.OpenMainUi -= OpenMainUi;
            _pluginInterface.UiBuilder.OpenConfigUi -= OpenMainUi;
            _contextMenu.OnMenuOpened -= OnMenuOpened;
            _framework.Update -= OnFrameworkUpdate;

            Runner.Stop();
            Runner.Dispose();
            _dtrEntry.Remove();

            _commandManager.RemoveHandler(CommandName);
            _windowSystem.RemoveAllWindows();
            _mainWindow.Dispose();
        }

        private void DrawUi() => _windowSystem.Draw();
        private void OpenMainUi() => _mainWindow.IsOpen = true;

        private void OnFrameworkUpdate(IFramework framework)
        {
            if (DateTime.UtcNow < _nextNearbyRefresh) return;
            _nextNearbyRefresh = DateTime.UtcNow + NearbyRefreshInterval;

            List.RefreshNearby();
            UpdateDtrEntry();
        }

        private void UpdateDtrEntry()
        {
            var nearby = List.NearbyEnabled();
            var show = Configuration.ShowDtrEntry && (nearby.Count > 0 || Runner.IsRunning);
            if (_dtrEntry.Shown != show) _dtrEntry.Shown = show;
            if (!show) return;

            var text = Runner.IsRunning
                ? $"Doting {Math.Min(Runner.Processed + 1, Runner.Total)}/{Runner.Total}"
                : $"Dote: {nearby.Count}";
            var tooltip = Runner.IsRunning
                ? "Doting... use /doteall stop to cancel."
                : "Click to dote on:\n" + string.Join("\n", nearby.OrderBy(m => m.Distance).Select(m => m.Entry.Label()));

            // Only touch the entry when something changed; every assignment rebuilds the bar node
            if (text != _dtrText)
            {
                _dtrText = text;
                _dtrEntry.Text = text;
            }
            if (tooltip != _dtrTooltip)
            {
                _dtrTooltip = tooltip;
                _dtrEntry.Tooltip = tooltip;
            }
        }

        // ---- Actions shared by the command, window, context menu and server info bar ----

        public void DoteAllNearby()
        {
            if (Runner.IsRunning) return;

            if (Configuration.Targets.Count == 0)
            {
                _chat.PrintError("Your dote list is empty. Add someone with /doteall add, or right-click a player → Add to Dote All.", ChatTag);
                return;
            }

            List.RefreshNearby();
            var nearby = List.NearbyEnabled();
            if (nearby.Count == 0)
            {
                _chat.Print("Nobody from your dote list is nearby.", ChatTag);
                return;
            }

            Runner.Start(nearby);
        }

        public void DoteOne(DoteTarget entry)
        {
            if (Runner.IsRunning) return;
            if (List.Nearby.TryGetValue(entry, out var match))
                Runner.Start(new[] { match });
            else
                _chat.Print($"{entry.Label()} isn't nearby.", ChatTag);
        }

        public (bool Ok, string Message) AddCharacter(IGameObject obj)
        {
            if (obj is not IPlayerCharacter pc)
                return (false, "That isn't a player.");
            if (pc.GameObjectId == _objectTable.LocalPlayer?.GameObjectId)
                return (false, "You can't add yourself.");

            var world = pc.HomeWorld.ValueNullable;
            if (world == null)
                return (false, "Couldn't read that player's home world.");

            return AddCharacter(pc.Name.ToString(), pc.HomeWorld.RowId, world.Value.Name.ExtractText());
        }

        public (bool Ok, string Message) AddCharacter(string name, uint worldId, string worldName)
        {
            var outcome = List.Add(name, worldId, worldName, out var entry);
            return outcome switch
            {
                AddOutcome.Added => (true, $"Added {entry.Label()} to your dote list."),
                AddOutcome.Updated => (true, $"Updated {entry.Name}'s home world to {entry.WorldName}."),
                _ => (false, $"{entry.Label()} is already on your dote list."),
            };
        }

        public (bool Ok, string Message) AddCharacterByText(string text)
        {
            if (!DoteList.TryParse(text, out var name, out var worldText))
                return (false, "Use the format First Last@World (the world is optional).");

            uint worldId = 0;
            var worldName = string.Empty;
            if (worldText.Length > 0 && !List.TryResolveWorld(worldText, out worldId, out worldName))
                return (false, $"\"{worldText}\" isn't a world I recognise.");

            return AddCharacter(name, worldId, worldName);
        }

        public void RemoveEntry(DoteTarget entry)
        {
            if (List.Remove(entry))
                _chat.Print($"Removed {entry.Label()} from your dote list.", ChatTag);
        }

        // ---- Command ----

        private void OnCommand(string command, string args)
        {
            var trimmed = args.Trim();
            var space = trimmed.IndexOf(' ');
            var sub = (space < 0 ? trimmed : trimmed[..space]).ToLowerInvariant();
            var rest = space < 0 ? string.Empty : trimmed[(space + 1)..].Trim();

            switch (sub)
            {
                case "":
                    DoteAllNearby();
                    break;
                case "add":
                    PrintResult(rest.ToLowerInvariant() switch
                    {
                        "" or "target" or "<t>" => TargetManager.Target == null
                            ? (false, "Target someone first, or use /doteall add First Last@World.")
                            : AddCharacter(TargetManager.Target),
                        "focus" or "<f>" => TargetManager.FocusTarget == null
                            ? (false, "You don't have a focus target.")
                            : AddCharacter(TargetManager.FocusTarget),
                        _ => AddCharacterByText(rest),
                    });
                    break;
                case "remove":
                case "rm":
                case "delete":
                    RemoveByText(rest);
                    break;
                case "list":
                    PrintList();
                    break;
                case "stop":
                case "cancel":
                    if (Runner.IsRunning) Runner.Stop();
                    else _chat.Print("Not doting right now.", ChatTag);
                    break;
                case "config":
                case "settings":
                case "ui":
                case "open":
                    _mainWindow.Toggle();
                    break;
                case "help":
                    _chat.Print(HelpText, ChatTag);
                    break;
                default:
                    _chat.PrintError($"Unknown option \"{sub}\". Try /doteall help.", ChatTag);
                    break;
            }
        }

        private void PrintResult((bool Ok, string Message) result)
        {
            if (result.Ok) _chat.Print(result.Message, ChatTag);
            else _chat.PrintError(result.Message, ChatTag);
        }

        private void RemoveByText(string text)
        {
            if (!DoteList.TryParse(text, out var name, out var worldText))
            {
                _chat.PrintError("Usage: /doteall remove First Last[@World]", ChatTag);
                return;
            }

            var matches = Configuration.Targets
                .Where(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase))
                .Where(t => worldText.Length == 0 || string.Equals(t.WorldName, worldText, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (matches.Count == 0)
                _chat.PrintError($"{name} isn't on your dote list.", ChatTag);
            else if (matches.Count > 1)
                _chat.PrintError($"More than one {name} is on your list. Add @World to pick one.", ChatTag);
            else
                RemoveEntry(matches[0]);
        }

        private void PrintList()
        {
            if (Configuration.Targets.Count == 0)
            {
                _chat.Print("Your dote list is empty.", ChatTag);
                return;
            }

            _chat.Print($"Your dote list ({Configuration.Targets.Count}):", ChatTag);
            foreach (var entry in Configuration.Targets)
            {
                var status = List.Nearby.ContainsKey(entry) ? "nearby" : "not here";
                var disabled = entry.Enabled ? string.Empty : ", skipped";
                _chat.Print($"  {entry.Label()} ({status}{disabled})", ChatTag);
            }
        }

        // ---- Context menu ----

        private void OnMenuOpened(IMenuOpenedArgs args)
        {
            if (!Configuration.ShowContextMenu || !_pluginInterface.UiBuilder.ShouldModifyUi) return;
            if (args.MenuType != ContextMenuType.Default || args.Target is not MenuTargetDefault target) return;
            if (args.AddonName != null && !ContextMenuAddons.Contains(args.AddonName)) return;

            var name = target.TargetName;
            var world = target.TargetHomeWorld.ValueNullable;
            if (string.IsNullOrEmpty(name) || world == null || target.TargetHomeWorld.RowId == 0) return;

            var local = _objectTable.LocalPlayer;
            if (local != null && name == local.Name.ToString() && target.TargetHomeWorld.RowId == local.HomeWorld.RowId) return;

            var worldId = target.TargetHomeWorld.RowId;
            var worldName = world.Value.Name.ExtractText();
            var existing = List.FindMatch(name, worldId);

            args.AddMenuItem(new MenuItem
            {
                Name = existing == null ? "Add to Dote All" : "Remove from Dote All",
                PrefixChar = 'D',
                PrefixColor = 561, // UIColor pink (#fa89b6)
                OnClicked = _ =>
                {
                    if (existing != null) RemoveEntry(existing);
                    else PrintResult(AddCharacter(name, worldId, worldName));
                },
            });
        }
    }
}
