using System;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Avatar;

namespace WTTG2MP.Game.Mirror
{
    /// <summary>
    /// Host side of the WTTG2+ building mirror (plus-plan P1, protocol 1.17): reads the elevator, keypad, killed lights,
    /// physical WTTG2+ items and remote VPNs every frame and sends <see cref="BuildingStateMsg"/> when they change.
    /// Completely inert on the original game.
    /// </summary>
    internal sealed class HostBuildingSync
    {
        readonly BuildingState state = new BuildingState();
        readonly BuildingStateSender sender = new BuildingStateSender();
        bool wasLive;
        bool readyInThisWorld;
        int readErrors;

        public BuildingState Current { get { return state; } }
        public bool HasWorld { get { return wasLive; } }
        public int StatesSent { get { return sender.Sent; } }

        public void OnGuestReady()
        {
            readyInThisWorld = true;
            sender.RequestFull();
        }

        public void Update(MpSession s, GhostManager ghosts, RemoteVPNObject guardVpn)
        {
            if (!GameCompat.Plus) return;
            bool live = GameBridge.Phase == GamePhase.Live && s.Active && s.OwnsWorld;
            if (!live)
            {
                if (wasLive)
                {
                    wasLive = false;
                    readyInThisWorld = false;
                    state.Reset();
                    sender.Reset();
                    BuildingObjects.ClearSceneCache();
                }
                return;
            }
            if (!wasLive)
            {
                wasLive = true;
                readErrors = 0;
                BuildingObjects.ClearSceneCache();
                BuildingObjects.ScanScene();
            }

            try
            {
                Vec3 head = new Vec3();
                bool hasHead = ghosts != null && ghosts.TryPeerHead(out head);
                BuildingObjects.Read(state, hasHead, head, guardVpn);
                if (ghosts != null && s.Mode == ModeId.Guard) ghosts.PeerStrongFlashlight = state.StrongFlashlightOwned;
            }
            catch (Exception e)
            {
                if (readErrors++ < 5) MpLog.Warn("building: could not read WTTG2+ building state: " + e.Message);
                return;
            }

            Flush(s);
        }

        /// <summary>Re-reads building state immediately (used by GuardHost between queued requests in the same frame).</summary>
        public void Refresh(GhostManager ghosts, RemoteVPNObject guardVpn)
        {
            if (!GameCompat.Plus || !wasLive) return;
            try
            {
                Vec3 head = new Vec3();
                bool hasHead = ghosts != null && ghosts.TryPeerHead(out head);
                BuildingObjects.Read(state, hasHead, head, guardVpn);
            }
            catch (Exception e)
            {
                if (readErrors++ < 5) MpLog.Warn("building: could not refresh WTTG2+ building state: " + e.Message);
            }
        }

        public void Flush(MpSession s)
        {
            if (!GameCompat.Plus || !wasLive || s == null || !s.SendsWorld || !s.Host.HasGuest || !s.Host.GuestReady || !readyInThisWorld) return;
            bool wasFull = sender.Sent == 0;
            if (sender.Update(state, MpSession.Now, m => s.Host.Send(m)) && wasFull)
                MpLog.Info("sent WTTG2+ building state: " + state.Summary());
        }
    }
}
