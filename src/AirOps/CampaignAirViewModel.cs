using System;
using System.Collections.Generic;

namespace WotsAirOps
{
    // The GUI sends the same commands that the portable acceptance harness exercises.
    public enum CampaignAirCommand { Launch, Transfer, Cancel, Divert, RecoverAll, ToggleLaunch, LaunchAll }

    public sealed class CampaignAirViewModel
    {
        public readonly AirOpsLedger ledger;
        public readonly CampaignAirQueue queue;
        public string selected = "", target = "", aircraft = "", task = "", feedback = "";
        public int count = 1;
        public bool isOpen;
        public int filter, preset;
        public int activeTab;
        public bool showAllOps;
        public string focusRow="";

        public CampaignAirViewModel(AirOpsLedger l, CampaignAirQueue q) { ledger = l; queue = q; }

        public void ChooseType(string type)
        {
            aircraft = type ?? "";
            count = 1;
            preset = 0;
        }

        public int SelectedReadyCount()
        {
            AirPlatformRoster r;
            if (!ledger.TryGetPlatform(selected, out r) || string.IsNullOrEmpty(aircraft)) return 0;
            AirInventoryEntry e = r.GetEntry(aircraft);
            return e == null ? 0 : Math.Max(0, e.readyCount);
        }

        public void AssignAll()
        {
            int max = SelectedReadyCount();
            count = max > 0 ? max : 1;
        }

        public int Presets()
        {
            return queue.PresetSource == null ? 0 : queue.PresetSource.Presets(aircraft);
        }

        public string PresetText()
        {
            string name;
            List<int> indexes;
            return queue.PresetSource != null && queue.PresetSource.ReadPreset(aircraft, preset, out name, out indexes) ? name : "";
        }

        public bool Open(string id)
        {
            AirPlatformRoster r;
            if (!ledger.TryGetPlatform(id, out r) || !r.isOperational) return false;
            isOpen = true;
            activeTab = 0;
            Select(id);
            feedback = "";
            return true;
        }

        public bool OpenTask(string id)
        {
            CampaignAirTask t = queue.Get(id);
            if (t == null) return false;
            isOpen = true;
            activeTab = 0;
            Select(t.homePlatformId);
            task = id; focusRow=id;showAllOps=false;
            feedback = "";
            return true;
        }

        public void Close()
        {
            isOpen = false;
            task = "";
            target = "";
            feedback = "";
        }

        public void Select(string id)
        {
            AirPlatformRoster r;
            if (!ledger.TryGetPlatform(id, out r)) return;
            selected = id;
            target = "";
            task = "";
            ChooseType("");
            string firstAny = "";
            foreach (AirInventoryEntry e in r.entries)
            {
                if (e.TotalCommitted <= 0) continue;
                if (firstAny.Length == 0) firstAny = e.aircraftPrefab;
                if (e.readyCount > 0) { aircraft = e.aircraftPrefab; break; }
            }
            if (aircraft.Length == 0 && firstAny.Length > 0) aircraft = firstAny;
        }

        public AirOpsDecision Run(CampaignAirCommand cmd)
        {
            if (!isOpen) return AirOpsDecision.Deny("WINDOW_CLOSED");
            AirOpsDecision d;
            string next = "";
            string selection = "";
            List<int> slots = new List<int>();
            bool nearTransfer = cmd == CampaignAirCommand.Transfer && !string.IsNullOrEmpty(target) && queue.Near(selected,target);
            bool dispatch = cmd == CampaignAirCommand.Launch ||
                (cmd == CampaignAirCommand.Transfer && !string.IsNullOrEmpty(target) && !nearTransfer);
            if (dispatch && Presets() > 0 && !queue.PresetSource.ReadPreset(aircraft, preset, out selection, out slots))
            {
                feedback = "INVALID_PRESET";
                return AirOpsDecision.Deny(feedback);
            }

            if (cmd == CampaignAirCommand.Launch)
            {
                d = queue.Dispatch(selected, "", aircraft, count, selection, slots, out next);
                if (d.allowed) task = next;
            }
            else if (cmd == CampaignAirCommand.Transfer)
            {
                if (string.IsNullOrEmpty(target)) d = AirOpsDecision.Deny("SELECT_TARGET");
                else if (nearTransfer) d = queue.Direct(selected, target, aircraft, count);
                else
                {
                    d = queue.Dispatch(selected, target, aircraft, count, selection, slots, out next);
                    if (d.allowed) task = next;
                }
            }
            else if (cmd == CampaignAirCommand.ToggleLaunch) {
                var t=queue.Get(task);d=t==null?AirOpsDecision.Deny("TASK_NOT_FOUND"):queue.SetLaunch(task,!t.launchOrdered);
            }
            else if(cmd==CampaignAirCommand.LaunchAll) d=queue.ArmAll(selected,showAllOps);
            else if (cmd == CampaignAirCommand.Cancel)
            {
                d = queue.Cancel(task);
                if (d.allowed) task = "";
            }
            else if (cmd == CampaignAirCommand.Divert)
            {
                d = queue.Divert(task, target);
            }
            else if (cmd == CampaignAirCommand.RecoverAll)
            {
                int recalled;
                d = queue.RecoverAll(selected, out recalled);
            }
            else
            {
                d = AirOpsDecision.Deny("INVALID_COMMAND");
            }

            int max = SelectedReadyCount();
            if (max > 0 && count > max) count = max;
            if (count < 1) count = 1;

            feedback = d.reasonCode;
            if (d.blockReasons != AirOpsBlockReason.None) feedback += ": " + d.blockReasons;
            return d;
        }
    }
}
