using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using WTTG2MP.Core.Interp;

namespace WTTG2MP.Core.State
{
    /// <summary>Who is riding the WTTG2+ elevator cabin.</summary>
    [Flags]
    public enum ElevatorRider : byte
    {
        None = 0,
        Host = 1,
        Guest = 2,
        Both = Host | Guest,
    }

    /// <summary>Where a remote VPN device is in the host's world.</summary>
    public enum VpnWhere : byte
    {
        /// <summary>Not yet purchased/activated.</summary>
        Absent = 0,
        /// <summary>On its apartment shelf spot, ready to pick up.</summary>
        Home = 1,
        /// <summary>Placed in the building.</summary>
        Placed = 2,
        /// <summary>Carried by the hacker (placement mode on the host).</summary>
        Hacker = 3,
        /// <summary>Carried by the guard (mode A).</summary>
        Guard = 4,
    }

    /// <summary>One remote VPN slot (WTTG2+ has 5: slots 0-1 level 1, slots 2-3 level 2, slot 4 level 3).</summary>
    public struct VpnInfo
    {
        public byte Slot;
        public byte Level;
        public VpnWhere Where;
        public Vec3 Pos;
        public Vec3 Rot;
    }

    /// <summary>
    /// WTTG2+ building state (plus-plan P1, protocol 1.17): the elevator cabin (position, floor, doors, light, riders,
    /// impostor doors), the main-door keypad (owned, locked, code), lights killed by the cult, the physical items WTTG2+
    /// adds to the building (sulphur boxes, router, tarot deck, hallway camera, strong flashlight) and remote VPNs.
    /// Plain data, no Unity; only sent when the host runs WTTG2+.
    /// </summary>
    public sealed class BuildingState
    {
        public const byte FormatVersion = 1;
        public const int MaxVpns = 8;
        public const int MaxKeypadCode = 99999;
        public const int MaxTarotCards = 10;
        public const byte KilledLightsAllMask = 0x1F; // 5 apartment light switches (lightSwitch01..05)
        public const byte ImpostorDoorsAllMask = 0x3F; // 6 built floors (1, 3, 5, 6, 8, 10)
        public const float SamePlace = 0.05f;
        public const float SameY = 0.02f;
        public const float SameAngle = 1.0f;

        /// <summary>Elevator shaft horizontal coordinates (world metres of the apartment scene).</summary>
        public const float ElevatorShaftX = -27.8527f;
        public const float ElevatorShaftZ = -6.2923f;
        /// <summary>Built floors served by the elevator, bottom to top (matches ImpostorDoorsMask bits 0..5).</summary>
        public static readonly byte[] ElevatorFloors = { 1, 3, 5, 6, 8, 10 };
        /// <summary>Cabin origin Y on each floor in <see cref="ElevatorFloors"/>.</summary>
        static readonly float[] ElevatorFloorYs = { 1.3548f, 12.6548f, 23.9648f, 29.6348f, 40.9348f, 52.2248f };

        // Elevator
        public bool ElevatorPresent;
        public bool ElevatorInteractive;
        public byte ElevatorFloor = 8;
        public byte ElevatorTargetFloor = 8;
        public float ElevatorY = 40.9348f;
        public float ElevatorDoorAngle;
        public bool ElevatorDoorActive = true;
        public bool ElevatorLightOn = true;
        public bool ElevatorMoving;
        public ElevatorRider ElevatorRider;
        /// <summary>Bit i (0..5) = floor impostor door active for ElevatorFloors[i].</summary>
        public byte ElevatorImpostorMask = 0x2F; // all floors except floor 8 (bit 4)

        // Keypad (MK-II Security Lock)
        public bool KeypadOwned;
        public bool KeypadLocked;
        public int KeypadCode = -1;

        // Apartment light switches killed by WTTG2+'s ElectricLightManager (bits 0..4 = lightSwitch01..05)
        public byte KilledLightsMask;

        // WTTG2+ physical building items
        public byte SulphurCount;
        public bool RouterOwned;
        public bool RouterActive;
        public byte RouterSwitch;
        public bool RouterJammed;
        public bool RouterLocked;
        public bool TarotOwned;
        public bool TarotOnTable;
        public byte TarotCardsLeft;
        public bool SecCamOwned;
        public bool StrongFlashlightOwned;

        // Remote VPNs (levels 1-3)
        public readonly List<VpnInfo> Vpns = new List<VpnInfo>();

        public static bool IsElevatorFloor(int floor)
        {
            return ElevatorFloorIndex(floor) >= 0;
        }

        public static int ElevatorFloorIndex(int floor)
        {
            for (int i = 0; i < ElevatorFloors.Length; i++)
                if (ElevatorFloors[i] == floor) return i;
            return -1;
        }

        public static float ElevatorFloorY(int floor)
        {
            int idx = ElevatorFloorIndex(floor);
            return idx >= 0 ? ElevatorFloorYs[idx] : 40.9348f;
        }

        /// <summary>Built floor whose cabin origin Y is closest to <paramref name="y"/>.</summary>
        public static byte NearestElevatorFloor(float y)
        {
            if (float.IsNaN(y) || float.IsInfinity(y)) return 8;
            int best = 0;
            float bestDist = Math.Abs(y - ElevatorFloorYs[0]);
            for (int i = 1; i < ElevatorFloorYs.Length; i++)
            {
                float d = Math.Abs(y - ElevatorFloorYs[i]);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = i;
                }
            }
            return ElevatorFloors[best];
        }

        /// <summary>
        /// Whether a player position (body or head) lies inside the elevator cabin at <paramref name="cabinY"/>.
        /// The corridor ends at x = -26.7; the cabin extends west from there around (-27.85, cabinY, -6.29).
        /// </summary>
        public static bool IsInsideElevator(Vec3 playerPos, float cabinY)
        {
            if (float.IsNaN(playerPos.X) || float.IsNaN(playerPos.Y) || float.IsNaN(playerPos.Z) || float.IsNaN(cabinY)) return false;
            return playerPos.X >= ElevatorShaftX - 1.6f && playerPos.X <= -26.75f
                && Math.Abs(playerPos.Z - ElevatorShaftZ) <= 1.4f
                && Math.Abs(playerPos.Y - cabinY) <= 1.8f;
        }

        public bool TryVpn(int slot, out VpnInfo info)
        {
            foreach (VpnInfo v in Vpns)
                if (v.Slot == slot)
                {
                    info = v;
                    return true;
                }
            info = default(VpnInfo);
            return false;
        }

        /// <summary>The slot of the remote VPN the guard currently carries, or -1.</summary>
        public int GuardVpnSlot()
        {
            foreach (VpnInfo v in Vpns) if (v.Where == VpnWhere.Guard) return v.Slot;
            return -1;
        }

        public void Reset()
        {
            ElevatorPresent = false;
            ElevatorInteractive = false;
            ElevatorFloor = 8;
            ElevatorTargetFloor = 8;
            ElevatorY = 40.9348f;
            ElevatorDoorAngle = 0f;
            ElevatorDoorActive = true;
            ElevatorLightOn = true;
            ElevatorMoving = false;
            ElevatorRider = ElevatorRider.None;
            ElevatorImpostorMask = 0x2F;
            KeypadOwned = false;
            KeypadLocked = false;
            KeypadCode = -1;
            KilledLightsMask = 0;
            SulphurCount = 0;
            RouterOwned = false;
            RouterActive = false;
            RouterSwitch = 0;
            RouterJammed = false;
            RouterLocked = false;
            TarotOwned = false;
            TarotOnTable = false;
            TarotCardsLeft = 0;
            SecCamOwned = false;
            StrongFlashlightOwned = false;
            Vpns.Clear();
        }

        public void CopyFrom(BuildingState o)
        {
            if (o == null) throw new ArgumentNullException("o");
            ElevatorPresent = o.ElevatorPresent;
            ElevatorInteractive = o.ElevatorInteractive;
            ElevatorFloor = o.ElevatorFloor;
            ElevatorTargetFloor = o.ElevatorTargetFloor;
            ElevatorY = o.ElevatorY;
            ElevatorDoorAngle = o.ElevatorDoorAngle;
            ElevatorDoorActive = o.ElevatorDoorActive;
            ElevatorLightOn = o.ElevatorLightOn;
            ElevatorMoving = o.ElevatorMoving;
            ElevatorRider = o.ElevatorRider;
            ElevatorImpostorMask = o.ElevatorImpostorMask;
            KeypadOwned = o.KeypadOwned;
            KeypadLocked = o.KeypadLocked;
            KeypadCode = o.KeypadCode;
            KilledLightsMask = o.KilledLightsMask;
            SulphurCount = o.SulphurCount;
            RouterOwned = o.RouterOwned;
            RouterActive = o.RouterActive;
            RouterSwitch = o.RouterSwitch;
            RouterJammed = o.RouterJammed;
            RouterLocked = o.RouterLocked;
            TarotOwned = o.TarotOwned;
            TarotOnTable = o.TarotOnTable;
            TarotCardsLeft = o.TarotCardsLeft;
            SecCamOwned = o.SecCamOwned;
            StrongFlashlightOwned = o.StrongFlashlightOwned;
            Vpns.Clear();
            Vpns.AddRange(o.Vpns);
        }

        public BuildingState Clone()
        {
            var c = new BuildingState();
            c.CopyFrom(this);
            return c;
        }

        static bool Near(Vec3 a, Vec3 b) { return Vec3.Distance(a, b) < SamePlace; }

        /// <summary>Same discrete state (ignoring continuous elevator Y and door rotation).</summary>
        public bool DiscreteSameAs(BuildingState o)
        {
            if (o == null) return false;
            if (ElevatorPresent != o.ElevatorPresent || ElevatorInteractive != o.ElevatorInteractive || ElevatorFloor != o.ElevatorFloor || ElevatorTargetFloor != o.ElevatorTargetFloor
                || ElevatorDoorActive != o.ElevatorDoorActive || ElevatorLightOn != o.ElevatorLightOn || ElevatorMoving != o.ElevatorMoving
                || ElevatorRider != o.ElevatorRider || ElevatorImpostorMask != o.ElevatorImpostorMask
                || KeypadOwned != o.KeypadOwned || KeypadLocked != o.KeypadLocked || KeypadCode != o.KeypadCode
                || KilledLightsMask != o.KilledLightsMask
                || SulphurCount != o.SulphurCount
                || RouterOwned != o.RouterOwned || RouterActive != o.RouterActive || RouterSwitch != o.RouterSwitch || RouterJammed != o.RouterJammed || RouterLocked != o.RouterLocked
                || TarotOwned != o.TarotOwned || TarotOnTable != o.TarotOnTable || TarotCardsLeft != o.TarotCardsLeft
                || SecCamOwned != o.SecCamOwned || StrongFlashlightOwned != o.StrongFlashlightOwned
                || Vpns.Count != o.Vpns.Count)
                return false;
            for (int i = 0; i < Vpns.Count; i++)
            {
                VpnInfo a = Vpns[i], b = o.Vpns[i];
                if (a.Slot != b.Slot || a.Level != b.Level || a.Where != b.Where) return false;
                if (a.Where == VpnWhere.Placed && (!Near(a.Pos, b.Pos) || !Near(a.Rot * 0.01f, b.Rot * 0.01f))) return false;
            }
            return true;
        }

        public bool SameAs(BuildingState o)
        {
            if (!DiscreteSameAs(o)) return false;
            if (!ElevatorPresent) return true;
            return Math.Abs(ElevatorY - o.ElevatorY) < SameY && Math.Abs(ElevatorDoorAngle - o.ElevatorDoorAngle) < SameAngle;
        }

        public void Write(BinaryWriter w)
        {
            if (Vpns.Count > MaxVpns) throw new InvalidOperationException("too many VPNs");
            w.Write(FormatVersion);
            w.Write(ElevatorPresent);
            w.Write(ElevatorInteractive);
            w.Write(ElevatorFloor);
            w.Write(ElevatorTargetFloor);
            w.Write(ElevatorY);
            w.Write(ElevatorDoorAngle);
            w.Write(ElevatorDoorActive);
            w.Write(ElevatorLightOn);
            w.Write(ElevatorMoving);
            w.Write((byte)ElevatorRider);
            w.Write(ElevatorImpostorMask);
            w.Write(KeypadOwned);
            w.Write(KeypadLocked);
            w.Write(KeypadCode);
            w.Write(KilledLightsMask);
            w.Write(SulphurCount);
            w.Write(RouterOwned);
            w.Write(RouterActive);
            w.Write(RouterSwitch);
            w.Write(RouterJammed);
            w.Write(RouterLocked);
            w.Write(TarotOwned);
            w.Write(TarotOnTable);
            w.Write(TarotCardsLeft);
            w.Write(SecCamOwned);
            w.Write(StrongFlashlightOwned);
            w.Write((byte)Vpns.Count);
            foreach (VpnInfo v in Vpns)
            {
                w.Write(v.Slot);
                w.Write(v.Level);
                w.Write((byte)v.Where);
                Protocol.Codec.WriteVec3(w, v.Pos);
                Protocol.Codec.WriteVec3(w, v.Rot);
            }
        }

        public void Read(BinaryReader r)
        {
            byte ver = r.ReadByte();
            if (ver < 1) throw new IOException("bad building state format " + ver);
            ElevatorPresent = r.ReadBoolean();
            ElevatorInteractive = r.ReadBoolean();
            ElevatorFloor = r.ReadByte();
            ElevatorTargetFloor = r.ReadByte();
            ElevatorY = r.ReadSingle();
            ElevatorDoorAngle = r.ReadSingle();
            ElevatorDoorActive = r.ReadBoolean();
            ElevatorLightOn = r.ReadBoolean();
            ElevatorMoving = r.ReadBoolean();
            byte rider = r.ReadByte();
            if (rider > (byte)ElevatorRider.Both) throw new IOException("bad elevator rider " + rider);
            ElevatorRider = (ElevatorRider)rider;
            ElevatorImpostorMask = (byte)(r.ReadByte() & ImpostorDoorsAllMask);
            if (ElevatorPresent)
            {
                if (!IsElevatorFloor(ElevatorFloor)) throw new IOException("bad elevator floor " + ElevatorFloor);
                if (!IsElevatorFloor(ElevatorTargetFloor)) throw new IOException("bad elevator target floor " + ElevatorTargetFloor);
                if (float.IsNaN(ElevatorY) || float.IsInfinity(ElevatorY) || Math.Abs(ElevatorY) > 200f)
                    throw new IOException("bad elevator Y " + ElevatorY);
                if (float.IsNaN(ElevatorDoorAngle) || float.IsInfinity(ElevatorDoorAngle))
                    throw new IOException("bad elevator door angle");
            }
            KeypadOwned = r.ReadBoolean();
            KeypadLocked = r.ReadBoolean();
            KeypadCode = r.ReadInt32();
            if (KeypadCode < -1 || KeypadCode > MaxKeypadCode) throw new IOException("bad keypad code " + KeypadCode);
            KilledLightsMask = (byte)(r.ReadByte() & KilledLightsAllMask);
            SulphurCount = r.ReadByte();
            RouterOwned = r.ReadBoolean();
            RouterActive = r.ReadBoolean();
            RouterSwitch = r.ReadByte();
            if (RouterSwitch > 4) throw new IOException("bad router switch " + RouterSwitch);
            RouterJammed = r.ReadBoolean();
            RouterLocked = r.ReadBoolean();
            TarotOwned = r.ReadBoolean();
            TarotOnTable = r.ReadBoolean();
            TarotCardsLeft = r.ReadByte();
            if (TarotCardsLeft > MaxTarotCards) throw new IOException("bad tarot cards " + TarotCardsLeft);
            SecCamOwned = r.ReadBoolean();
            StrongFlashlightOwned = r.ReadBoolean();
            int n = r.ReadByte();
            if (n > MaxVpns) throw new IOException("too many VPNs: " + n);
            Vpns.Clear();
            for (int i = 0; i < n; i++)
            {
                byte slot = r.ReadByte();
                byte level = r.ReadByte();
                byte where = r.ReadByte();
                if (where > (byte)VpnWhere.Guard) throw new IOException("bad VPN state " + where);
                Vec3 pos = Protocol.Codec.ReadVec3(r);
                Vec3 rot = Protocol.Codec.ReadVec3(r);
                Vpns.Add(new VpnInfo { Slot = slot, Level = level, Where = (VpnWhere)where, Pos = pos, Rot = rot });
            }
        }

        public string Summary()
        {
            var sb = new StringBuilder();
            if (ElevatorPresent)
                sb.Append("elevator F").Append(ElevatorFloor).Append(ElevatorMoving ? "->F" + ElevatorTargetFloor : "")
                  .Append(" (y=").Append(ElevatorY.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append(')');
            else sb.Append("no elevator");
            sb.Append(", keypad ");
            if (KeypadOwned) sb.Append(KeypadLocked ? "locked" : "unlocked").Append(" ").Append(KeypadCode >= 0 ? KeypadCode.ToString("D5") : "-----");
            else sb.Append("none");
            if (KilledLightsMask != 0) sb.Append(", killed lights 0x").Append(KilledLightsMask.ToString("x"));
            if (SulphurCount > 0) sb.Append(", sulphur ").Append(SulphurCount);
            if (RouterOwned) sb.Append(", router ").Append(RouterActive ? "ch" + RouterSwitch : "off").Append(RouterJammed ? "(jammed)" : "");
            if (TarotOwned) sb.Append(", tarot ").Append(TarotOnTable ? TarotCardsLeft + " left" : "empty");
            if (SecCamOwned) sb.Append(", seccam");
            if (StrongFlashlightOwned) sb.Append(", strong torch");
            int ownedVpns = 0;
            foreach (VpnInfo v in Vpns) if (v.Where != VpnWhere.Absent) ownedVpns++;
            if (ownedVpns > 0) sb.Append(", vpns ").Append(ownedVpns);
            return sb.ToString();
        }
    }

    /// <summary>
    /// Host side: sends <see cref="Protocol.BuildingStateMsg"/> after Ready (Full), immediately whenever discrete building
    /// state changes, and at up to 20 Hz while only continuous elevator position/door angle changes.
    /// </summary>
    public sealed class BuildingStateSender
    {
        public double MotionInterval = 0.05;

        BuildingState lastSent;
        bool needFull = true;
        double lastSentAt = -100;

        public int Sent { get; private set; }

        public void RequestFull() { needFull = true; }

        public void Reset()
        {
            lastSent = null;
            needFull = true;
            lastSentAt = -100;
        }

        public bool Update(BuildingState current, double now, Func<Protocol.IMessage, bool> send)
        {
            if (current == null) return false;
            bool discrete = needFull || lastSent == null || !lastSent.DiscreteSameAs(current);
            if (!discrete)
            {
                if (lastSent.SameAs(current)) return false;
                if (now - lastSentAt < MotionInterval) return false;
            }
            if (!send(new Protocol.BuildingStateMsg { State = current.Clone(), Full = needFull })) return false;
            if (lastSent == null) lastSent = current.Clone();
            else lastSent.CopyFrom(current);
            needFull = false;
            lastSentAt = now;
            Sent++;
            return true;
        }
    }
}
