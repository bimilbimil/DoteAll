using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using DoteAll.Core;
using DoteAll.Services;
using ImGui = Dalamud.Bindings.ImGui.ImGui;

namespace DoteAll.UI
{
    public class MainWindow : Window, IDisposable
    {
        private static readonly Vector4 Pink = new(0.98f, 0.54f, 0.71f, 1f);
        private static readonly Vector4 Green = new(0.50f, 0.86f, 0.50f, 1f);
        private static readonly Vector4 Red = new(0.95f, 0.45f, 0.45f, 1f);

        private readonly DoteAllPlugin _plugin;
        private readonly Configuration _config;

        private string _nameInput = string.Empty;
        private string _worldInput = string.Empty;
        private string _feedback;
        private bool _feedbackIsError;

        public MainWindow(DoteAllPlugin plugin)
            : base("Dote All##DoteAllMain")
        {
            _plugin = plugin;
            _config = plugin.Configuration;
            Size = new Vector2(600, 460);
            SizeCondition = ImGuiCond.FirstUseEver;
            SizeConstraints = new WindowSizeConstraints
            {
                MinimumSize = new Vector2(460, 320),
                MaximumSize = new Vector2(1400, 1400),
            };
        }

        public override void Draw()
        {
            if (!ImGui.BeginTabBar("##DoteAllTabs")) return;

            if (ImGui.BeginTabItem("Dote List"))
            {
                DrawRunControls();
                ImGui.Separator();
                DrawAddControls();
                ImGui.Separator();
                DrawList();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem("Settings"))
            {
                DrawSettings();
                ImGui.EndTabItem();
            }

            ImGui.EndTabBar();
        }

        private void DrawRunControls()
        {
            var runner = _plugin.Runner;
            if (runner.IsRunning)
            {
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Stop, "Stop"))
                    runner.Stop();
                ImGui.SameLine();
                ImGui.TextColored(Pink, $"Doting {Math.Min(runner.Processed + 1, runner.Total)}/{runner.Total}: {runner.CurrentName}");
                return;
            }

            var nearby = _plugin.List.NearbyEnabled().Count;
            using (ImRaii.Disabled(nearby == 0))
            {
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Heart, $"Dote All ({nearby} nearby)", Pink))
                    _plugin.DoteAllNearby();
            }
            if (nearby == 0 && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("Nobody from your list is nearby.");

            if (!string.IsNullOrEmpty(runner.LastSummary))
            {
                ImGui.PushTextWrapPos();
                ImGui.TextDisabled(runner.LastSummary);
                ImGui.PopTextWrapPos();
            }
        }

        private void DrawAddControls()
        {
            var target = _plugin.TargetManager.Target as IPlayerCharacter;
            using (ImRaii.Disabled(target == null))
            {
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Crosshairs, "Add current target"))
                    ShowFeedback(_plugin.AddCharacter(target));
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(target == null ? "Target a player first." : $"Add {target.Name}");

            ImGui.SameLine();
            var focus = _plugin.TargetManager.FocusTarget as IPlayerCharacter;
            using (ImRaii.Disabled(focus == null))
            {
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Eye, "Add focus target"))
                    ShowFeedback(_plugin.AddCharacter(focus));
            }
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(focus == null ? "Set a player as your focus target first." : $"Add {focus.Name}");

            ImGui.SetNextItemWidth(180);
            var submit = ImGui.InputTextWithHint("##name", "First Last", ref _nameInput, 32, ImGuiInputTextFlags.EnterReturnsTrue);
            ImGui.SameLine();
            ImGui.SetNextItemWidth(130);
            submit |= ImGui.InputTextWithHint("##world", "World (optional)", ref _worldInput, 32, ImGuiInputTextFlags.EnterReturnsTrue);
            ImGui.SameLine();
            using (ImRaii.Disabled(string.IsNullOrWhiteSpace(_nameInput)))
            {
                submit |= ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Plus, "Add");
            }

            if (submit && !string.IsNullOrWhiteSpace(_nameInput))
            {
                var text = string.IsNullOrWhiteSpace(_worldInput) ? _nameInput : $"{_nameInput}@{_worldInput}";
                var result = _plugin.AddCharacterByText(text);
                ShowFeedback(result);
                if (result.Ok)
                {
                    _nameInput = string.Empty;
                    _worldInput = string.Empty;
                }
            }

            if (!string.IsNullOrEmpty(_feedback))
                ImGui.TextColored(_feedbackIsError ? Red : Green, _feedback);
        }

        private void ShowFeedback((bool Ok, string Message) result)
        {
            _feedback = result.Message;
            _feedbackIsError = !result.Ok;
        }

        private void DrawList()
        {
            var targets = _config.Targets;
            if (targets.Count == 0)
            {
                ImGui.Spacing();
                ImGui.TextWrapped("Your dote list is empty. Target someone and click \"Add current target\", "
                    + "right-click a player and choose \"Add to Dote All\", or type /doteall add First Last@World.");
                return;
            }

            const ImGuiTableFlags flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg
                | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingStretchProp;
            if (!ImGui.BeginTable("##DoteTargets", 6, flags, new Vector2(0, ImGui.GetContentRegionAvail().Y)))
                return;

            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn("##on", ImGuiTableColumnFlags.WidthFixed, 24);
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch, 3f);
            ImGui.TableSetupColumn("World", ImGuiTableColumnFlags.WidthStretch, 1.6f);
            ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthStretch, 1.6f);
            ImGui.TableSetupColumn("Last doted", ImGuiTableColumnFlags.WidthStretch, 1.5f);
            ImGui.TableSetupColumn("##actions", ImGuiTableColumnFlags.WidthFixed, 60);
            ImGui.TableHeadersRow();

            DoteTarget toRemove = null;
            var nearby = _plugin.List.Nearby;
            var running = _plugin.Runner.IsRunning;

            for (var i = 0; i < targets.Count; i++)
            {
                var entry = targets[i];
                using var id = ImRaii.PushId(i);
                ImGui.TableNextRow();

                ImGui.TableNextColumn();
                var enabled = entry.Enabled;
                if (ImGui.Checkbox("##enabled", ref enabled))
                {
                    entry.Enabled = enabled;
                    _config.Save();
                }
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip(enabled ? "Included in /doteall" : "Skipped by /doteall");

                ImGui.TableNextColumn();
                if (entry.Enabled) ImGui.TextUnformatted(entry.Name);
                else ImGui.TextDisabled(entry.Name);

                ImGui.TableNextColumn();
                if (entry.AnyWorld()) ImGui.TextDisabled("Any");
                else ImGui.TextUnformatted(entry.WorldName);

                ImGui.TableNextColumn();
                var isNearby = nearby.TryGetValue(entry, out var match);
                if (isNearby) ImGui.TextColored(Green, $"Nearby ({match.Distance:0}y)");
                else ImGui.TextDisabled("Not here");

                ImGui.TableNextColumn();
                ImGui.TextDisabled(FormatAgo(entry.LastDoted));

                ImGui.TableNextColumn();
                using (ImRaii.Disabled(!isNearby || running))
                {
                    if (ImGuiComponents.IconButton("##dote", FontAwesomeIcon.Heart))
                        _plugin.DoteOne(entry);
                }
                if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGui.SetTooltip(isNearby ? $"Dote on {entry.Name} now" : $"{entry.Name} isn't nearby");

                ImGui.SameLine();
                if (ImGuiComponents.IconButton("##remove", FontAwesomeIcon.Trash) && ImGui.GetIO().KeyCtrl)
                    toRemove = entry;
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Ctrl+click to remove");
            }

            ImGui.EndTable();

            if (toRemove != null)
                _plugin.RemoveEntry(toRemove);
        }

        private void DrawSettings()
        {
            var delay = _config.DelaySeconds;
            ImGui.SetNextItemWidth(220);
            if (ImGui.SliderFloat("Delay between dotes", ref delay, DoteRunner.MinDelaySeconds, DoteRunner.MaxDelaySeconds, "%.1f s"))
                _config.DelaySeconds = delay;
            if (ImGui.IsItemDeactivatedAfterEdit())
                _config.Save();
            ImGuiComponents.HelpMarker("How long to wait after each dote before targeting the next person. "
                + "Gives the animation time to play.");

            var motionOnly = _config.MotionOnly;
            if (ImGui.Checkbox("Motion only (no \"You dote on...\" chat message)", ref motionOnly))
            {
                _config.MotionOnly = motionOnly;
                _config.Save();
            }

            var restore = _config.RestoreTarget;
            if (ImGui.Checkbox("Restore my previous target afterwards", ref restore))
            {
                _config.RestoreTarget = restore;
                _config.Save();
            }

            var contextMenu = _config.ShowContextMenu;
            if (ImGui.Checkbox("Show \"Add to Dote All\" in right-click menus", ref contextMenu))
            {
                _config.ShowContextMenu = contextMenu;
                _config.Save();
            }

            var dtr = _config.ShowDtrEntry;
            if (ImGui.Checkbox("Show nearby count in the server info bar", ref dtr))
            {
                _config.ShowDtrEntry = dtr;
                _config.Save();
            }
            ImGuiComponents.HelpMarker("Shows \"Dote: N\" in the top-right bar when people from your list are nearby. "
                + "Click it to dote on all of them.");

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();
            ImGui.TextColored(Pink, "Commands");
            if (!ImGui.BeginTable("##Commands", 2, ImGuiTableFlags.SizingFixedFit)) return;
            foreach (var (command, help) in Commands)
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.TextUnformatted(command);
                ImGui.TableNextColumn();
                ImGui.TextDisabled(help);
            }
            ImGui.EndTable();
        }

        private static readonly (string Command, string Help)[] Commands =
        {
            ("/doteall", "Dote on everyone nearby from your list"),
            ("/doteall add", "Add your current target"),
            ("/doteall add focus", "Add your focus target"),
            ("/doteall add First Last@World", "Add someone by name"),
            ("/doteall remove First Last", "Remove someone"),
            ("/doteall list", "Print your list in chat"),
            ("/doteall stop", "Stop doting"),
            ("/doteall config", "Open this window"),
        };

        private static string FormatAgo(DateTime? when)
        {
            if (when == null) return "Never";
            var ago = DateTime.Now - when.Value;
            if (ago.TotalMinutes < 1) return "Just now";
            if (ago.TotalHours < 1) return $"{(int)ago.TotalMinutes}m ago";
            if (ago.TotalDays < 1) return $"{(int)ago.TotalHours}h ago";
            return $"{(int)ago.TotalDays}d ago";
        }

        public void Dispose() { }
    }
}
