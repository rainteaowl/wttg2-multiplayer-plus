using System;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Mirror
{
    /// <summary>
    /// Guest side of the WTTG2+ building mirror (plus-plan P1, protocol 1.17): applies the host's
    /// <see cref="BuildingStateMsg"/> to the guest's world every frame under <see cref="Replay"/>. Completely inert on
    /// the original game.
    /// </summary>
    internal sealed class GuestBuildingMirror
    {
        BuildingState target;
        bool targetFull;
        bool wasLive;
        bool guestRiding;
        int pendingVpnTake = -1;
        double pendingVpnAt = -100;
        int errors;

        public BuildingState Target { get { return target; } }
        public bool GuestRiding { get { return guestRiding; } }
        public int StatesReceived { get { return received; } }
        public int ApplyErrors { get { return errors; } }
        int received;

        public void SetPendingVpnTake(int slot)
        {
            pendingVpnTake = slot;
            pendingVpnAt = MpSession.Now;
        }

        public bool Handle(IMessage msg)
        {
            var b = msg as BuildingStateMsg;
            if (b == null) return false;
            target = b.State;
            if (b.Full) targetFull = true;
            received++;
            if (b.Full) MpLog.Info("WTTG2+ building state received: " + b.State.Summary());
            return true;
        }

        public void Reset()
        {
            BuildingObjects.EndGuestRide(ref guestRiding);
            target = null;
            targetFull = false;
            pendingVpnTake = -1;
        }

        public void Update(MpSession s, GuestMirror mirror)
        {
            if (!GameCompat.Plus) return;
            bool live = GameBridge.Phase == GamePhase.Live && mirror.MirrorWorld;
            if (!live)
            {
                if (wasLive)
                {
                    wasLive = false;
                    Reset();
                    BuildingObjects.ClearSceneCache();
                }
                return;
            }
            if (!wasLive)
            {
                wasLive = true;
                errors = 0;
                BuildingObjects.ClearSceneCache();
                BuildingObjects.ScanScene();
            }
            if (!s.IsGuestActive || s.Guest == null || !s.Guest.IsConnected)
            {
                // Never trap the guest locked inside a moving elevator if the host disconnects mid-ride.
                BuildingObjects.EndGuestRide(ref guestRiding);
            }
            if (pendingVpnTake >= 0 && MpSession.Now - pendingVpnAt > 6.0) pendingVpnTake = -1;
            if (target == null) return;

            bool full = targetFull;
            targetFull = false;
            bool guardMode = s.Role == Role.Guest && s.Mode == ModeId.Guard;
            Replay.Begin();
            try
            {
                BuildingObjects.Apply(target, full, guardMode, ref guestRiding, ref pendingVpnTake);
            }
            catch (Exception e)
            {
                errors++;
                if (errors <= 5) MpLog.Error("WTTG2+ building mirror failed: " + (e.InnerException ?? e));
            }
            finally
            {
                Replay.End();
            }
        }
    }
}
