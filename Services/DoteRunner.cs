using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using DoteAll.Core;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace DoteAll.Services
{
    // Works through a queue of nearby list members one per step on the framework thread:
    // target them, wait a moment for the target to register, /dote, then wait the configured delay.
    public sealed class DoteRunner : IDisposable
    {
        public const ushort DoteEmoteId = 146;
        public const float MinDelaySeconds = 1.0f;
        public const float MaxDelaySeconds = 10.0f;
        private const int TargetSettleMs = 250;

        private enum Step { Target, Emote }

        private readonly Configuration _config;
        private readonly IFramework _framework;
        private readonly IObjectTable _objectTable;
        private readonly ITargetManager _targetManager;
        private readonly ICondition _condition;
        private readonly IClientState _clientState;
        private readonly IChatGui _chat;
        private readonly IPluginLog _log;
        private readonly string _doteCommand;

        private readonly Queue<NearbyMatch> _queue = new();
        private readonly List<string> _doted = new();
        private readonly List<string> _missed = new();
        private NearbyMatch _current;
        private Step _step;
        private DateTime _nextActionAt;
        private bool _hadOriginalTarget;
        private ulong _originalTargetId;

        public bool IsRunning { get; private set; }
        public int Total { get; private set; }
        public int Processed { get; private set; }
        public string CurrentName { get; private set; }
        public string LastSummary { get; private set; }

        public DoteRunner(
            Configuration config,
            IFramework framework,
            IObjectTable objectTable,
            ITargetManager targetManager,
            ICondition condition,
            IClientState clientState,
            IDataManager dataManager,
            IChatGui chat,
            IPluginLog log)
        {
            _config = config;
            _framework = framework;
            _objectTable = objectTable;
            _targetManager = targetManager;
            _condition = condition;
            _clientState = clientState;
            _chat = chat;
            _log = log;

            // Use the client-language command so this works on JP/DE/FR clients too
            var emote = dataManager.GetExcelSheet<Emote>().GetRowOrDefault(DoteEmoteId);
            var command = emote?.TextCommand.ValueNullable?.Command.ExtractText();
            _doteCommand = string.IsNullOrEmpty(command) ? "/dote" : command;

            _framework.Update += OnUpdate;
        }

        public void Dispose()
        {
            _framework.Update -= OnUpdate;
        }

        public bool Start(IEnumerable<NearbyMatch> matches)
        {
            if (IsRunning)
            {
                _chat.PrintError("Already doting. Use /doteall stop to cancel.", DoteAllPlugin.ChatTag);
                return false;
            }

            if (!CanDoteNow(out var reason))
            {
                _chat.PrintError(reason, DoteAllPlugin.ChatTag);
                return false;
            }

            // One dote per person even if two list entries match them; closest first
            var ordered = matches
                .GroupBy(m => m.GameObjectId)
                .Select(g => g.First())
                .OrderBy(m => m.Distance)
                .ToList();
            if (ordered.Count == 0) return false;

            _queue.Clear();
            foreach (var match in ordered) _queue.Enqueue(match);
            _doted.Clear();
            _missed.Clear();
            Total = ordered.Count;
            Processed = 0;
            CurrentName = null;

            var original = _targetManager.Target;
            _hadOriginalTarget = original != null;
            _originalTargetId = original?.GameObjectId ?? 0;

            _step = Step.Target;
            _nextActionAt = DateTime.MinValue;
            IsRunning = true;

            _chat.Print($"Doting on {Total} {(Total == 1 ? "person" : "people")}...", DoteAllPlugin.ChatTag);
            return true;
        }

        public void Stop()
        {
            if (IsRunning) Finish(cancelled: true, reason: null);
        }

        private unsafe bool CanDoteNow(out string reason)
        {
            reason = null;
            if (_objectTable.LocalPlayer == null)
                reason = "You need to be logged in.";
            else if (IsTransitioning())
                reason = "You can't dote right now.";
            else if (_condition[ConditionFlag.InCombat])
                reason = "You can't dote while in combat.";
            else if (_condition[ConditionFlag.BoundByDuty] || _clientState.IsPvP)
                reason = "Dote All is disabled in duties and PvP.";
            else
            {
                var uiState = UIState.Instance();
                if (uiState != null && !uiState->IsEmoteUnlocked(DoteEmoteId))
                    reason = "You haven't unlocked the /dote emote yet.";
            }

            return reason == null;
        }

        private bool IsTransitioning() =>
            _condition[ConditionFlag.BetweenAreas]
            || _condition[ConditionFlag.BetweenAreas51]
            || _condition[ConditionFlag.WatchingCutscene]
            || _condition[ConditionFlag.WatchingCutscene78]
            || _condition[ConditionFlag.OccupiedInCutSceneEvent];

        private void OnUpdate(IFramework framework)
        {
            if (!IsRunning) return;

            if (_objectTable.LocalPlayer == null || IsTransitioning() || _condition[ConditionFlag.InCombat])
            {
                Finish(cancelled: true, reason: "interrupted");
                return;
            }

            if (DateTime.UtcNow < _nextActionAt) return;

            try
            {
                if (_step == Step.Target)
                    TargetNext();
                else
                    DoteCurrent();
            }
            catch (Exception ex)
            {
                _log.Error(ex, "[DoteAll] Dote run failed");
                Finish(cancelled: true, reason: "something went wrong, see /xllog");
            }
        }

        private void TargetNext()
        {
            if (!_queue.TryDequeue(out _current))
            {
                Finish(cancelled: false, reason: null);
                return;
            }

            CurrentName = _current.Entry.Name;

            // Re-resolve every time: the person may have left since the run started
            if (_objectTable.SearchById(_current.GameObjectId) is not IPlayerCharacter pc || !pc.IsTargetable)
            {
                _missed.Add(_current.Entry.Name);
                Processed++;
                return;
            }

            _targetManager.Target = pc;
            _step = Step.Emote;
            _nextActionAt = DateTime.UtcNow.AddMilliseconds(TargetSettleMs);
        }

        private void DoteCurrent()
        {
            _step = Step.Target;
            Processed++;

            if (_targetManager.Target?.GameObjectId != _current.GameObjectId)
            {
                _missed.Add(_current.Entry.Name);
                return;
            }

            ChatHelper.SendCommand(_config.MotionOnly ? $"{_doteCommand} motion" : _doteCommand);
            _current.Entry.LastDoted = DateTime.Now;
            _doted.Add(_current.Entry.Name);

            var delay = Math.Clamp(_config.DelaySeconds, MinDelaySeconds, MaxDelaySeconds);
            _nextActionAt = DateTime.UtcNow.AddSeconds(delay);
        }

        private void Finish(bool cancelled, string reason)
        {
            IsRunning = false;
            _queue.Clear();
            CurrentName = null;

            if (_config.RestoreTarget && _objectTable.LocalPlayer != null)
            {
                // Clears the target if the original one is gone, which matches having had none
                _targetManager.Target = _hadOriginalTarget ? _objectTable.SearchById(_originalTargetId) : null;
            }

            if (_doted.Count > 0) _config.Save();

            var summary = _doted.Count == 0
                ? "Didn't dote on anyone."
                : $"Doted on {_doted.Count}: {string.Join(", ", _doted)}.";
            if (_missed.Count > 0)
                summary += $" Couldn't reach: {string.Join(", ", _missed)}.";
            if (cancelled)
                summary = $"Stopped{(reason != null ? $" ({reason})" : "")}. {summary}";

            LastSummary = summary;
            _chat.Print(summary, DoteAllPlugin.ChatTag);
        }
    }
}
