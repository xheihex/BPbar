// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace BPbar
{
    internal sealed class ReconnectFeedback
    {
        private readonly Dictionary<string, DeviceState> states = new Dictionary<string, DeviceState>(StringComparer.OrdinalIgnoreCase);
        private bool panelVisible;
        private long panelOpening;

        private struct DeviceState
        {
            public ReconnectStatus Status;
            public long FailureOpening;
        }

        public void SetPanelVisible(bool visible)
        {
            if (visible && !panelVisible) panelOpening++;
            panelVisible = visible;
        }

        public void SetStatus(string address, ReconnectStatus status)
        {
            var state = new DeviceState { Status = status };
            if (status == ReconnectStatus.Failed)
                state.FailureOpening = panelVisible ? panelOpening : panelOpening + 1;
            states[BluetoothConnection.Normalize(address)] = state;
        }

        public bool Remove(string address)
        {
            return states.Remove(BluetoothConnection.Normalize(address));
        }

        public ReconnectStatus GetStatus(string address)
        {
            return GetState(address).Status;
        }

        public ReconnectStatus GetDisplayStatus(string address)
        {
            return GetDisplayStatus(address, false);
        }

        public ReconnectStatus GetDisplayStatus(string address, bool preparingToShow)
        {
            DeviceState state = GetState(address);
            if (state.Status != ReconnectStatus.Failed) return state.Status;
            if (!panelVisible && !preparingToShow) return ReconnectStatus.Idle;

            long opening = panelVisible ? panelOpening : panelOpening + 1;
            return state.FailureOpening == opening ? ReconnectStatus.Failed : ReconnectStatus.Idle;
        }

        private DeviceState GetState(string address)
        {
            DeviceState state;
            states.TryGetValue(BluetoothConnection.Normalize(address), out state);
            return state;
        }
    }
}
