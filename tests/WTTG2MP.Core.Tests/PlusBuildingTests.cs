using System.Collections.Generic;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>WTTG2+ building sync (plus-plan P1, protocol 1.17): elevator, keypad, killed lights, items, VPNs, cameras and anomalies.</summary>
    public class PlusBuildingTests
    {
        static T RoundTrip<T>(T msg) where T : IMessage
        {
            MsgType t;
            return (T)Codec.Decode(Codec.Encode(msg), out t);
        }

        static BuildingState SampleBuilding()
        {
            var b = new BuildingState
            {
                ElevatorPresent = true,
                ElevatorInteractive = true,
                ElevatorFloor = 8,
                ElevatorTargetFloor = 1,
                ElevatorY = 27.5f,
                ElevatorDoorAngle = -45f,
                ElevatorDoorActive = true,
                ElevatorLightOn = true,
                ElevatorMoving = true,
                ElevatorRider = ElevatorRider.Both,
                ElevatorImpostorMask = 0x2F,
                KeypadOwned = true,
                KeypadLocked = true,
                KeypadCode = 42019,
                KilledLightsMask = 0x05,
                SulphurCount = 3,
                RouterOwned = true,
                RouterActive = true,
                RouterSwitch = 2,
                RouterJammed = true,
                TarotOwned = true,
                TarotOnTable = true,
                TarotCardsLeft = 7,
                SecCamOwned = true,
                StrongFlashlightOwned = true,
            };
            b.Vpns.Add(new VpnInfo { Slot = 0, Level = 1, Where = VpnWhere.Placed, Pos = new Vec3(1f, 40f, -2f), Rot = new Vec3(0f, 90f, 0f) });
            b.Vpns.Add(new VpnInfo { Slot = 2, Level = 2, Where = VpnWhere.Home });
            b.Vpns.Add(new VpnInfo { Slot = 4, Level = 3, Where = VpnWhere.Guard });
            return b;
        }

        [Fact]
        public void Building_state_round_trips_through_codec()
        {
            BuildingState orig = SampleBuilding();
            BuildingStateMsg decoded = RoundTrip(new BuildingStateMsg { Full = true, State = orig });
            Assert.True(decoded.Full);
            Assert.True(orig.SameAs(decoded.State));
            Assert.Equal(42019, decoded.State.KeypadCode);
            Assert.Equal(ElevatorRider.Both, decoded.State.ElevatorRider);
            Assert.Equal(3, decoded.State.Vpns.Count);
            Assert.Equal(VpnWhere.Guard, decoded.State.Vpns[2].Where);
            Assert.Contains("elevator F8->F1", decoded.State.Summary());
            Assert.Contains("keypad locked 42019", decoded.State.Summary());
        }

        [Fact]
        public void Building_state_rejects_malformed_wire_values()
        {
            MsgType t;
            BuildingState badFloor = SampleBuilding();
            badFloor.ElevatorFloor = 7; // unbuilt floor
            Assert.Throws<ProtocolException>(() => Codec.Decode(Codec.Encode(new BuildingStateMsg { State = badFloor }), out t));

            BuildingState badCode = SampleBuilding();
            badCode.KeypadCode = 100000;
            Assert.Throws<ProtocolException>(() => Codec.Decode(Codec.Encode(new BuildingStateMsg { State = badCode }), out t));

            BuildingState badSwitch = SampleBuilding();
            badSwitch.RouterSwitch = 5;
            Assert.Throws<ProtocolException>(() => Codec.Decode(Codec.Encode(new BuildingStateMsg { State = badSwitch }), out t));

            BuildingState badTarot = SampleBuilding();
            badTarot.TarotCardsLeft = 11;
            Assert.Throws<ProtocolException>(() => Codec.Decode(Codec.Encode(new BuildingStateMsg { State = badTarot }), out t));

            BuildingState badY = SampleBuilding();
            badY.ElevatorY = float.NaN;
            Assert.Throws<ProtocolException>(() => Codec.Decode(Codec.Encode(new BuildingStateMsg { State = badY }), out t));
        }

        [Fact]
        public void Elevator_inside_bounds_separate_cabin_from_hallway()
        {
            float floor8 = BuildingState.ElevatorFloorY(8);
            Assert.True(BuildingState.IsInsideElevator(new Vec3(-27.85f, floor8, -6.29f), floor8));
            Assert.False(BuildingState.IsInsideElevator(new Vec3(-26.0f, floor8, -6.29f), floor8)); // hallway outside door
            Assert.False(BuildingState.IsInsideElevator(new Vec3(-27.85f, BuildingState.ElevatorFloorY(1), -6.29f), floor8)); // wrong floor
            Assert.False(BuildingState.IsInsideElevator(new Vec3(float.NaN, floor8, -6.29f), floor8));
            Assert.Equal(3, BuildingState.NearestElevatorFloor(BuildingState.ElevatorFloorY(3)));
            Assert.Equal(10, BuildingState.NearestElevatorFloor(BuildingState.ElevatorFloorY(10) - 0.5f));
            Assert.Equal(8, BuildingState.NearestElevatorFloor(float.NaN));
        }

        [Fact]
        public void Building_sender_rate_limits_motion_but_sends_discrete_changes_immediately()
        {
            var sender = new BuildingStateSender { MotionInterval = 0.05 };
            var sent = new List<BuildingStateMsg>();
            var b = new BuildingState { ElevatorPresent = true, ElevatorFloor = 8, ElevatorTargetFloor = 8, ElevatorY = BuildingState.ElevatorFloorY(8) };

            Assert.True(sender.Update(b, 1.0, m => { sent.Add((BuildingStateMsg)m); return true; }));
            Assert.True(sent[0].Full);
            Assert.False(sender.Update(b, 1.01, m => { sent.Add((BuildingStateMsg)m); return true; }));

            // Continuous motion within MotionInterval is held back, then sent once due
            b.ElevatorY -= 0.1f;
            Assert.False(sender.Update(b, 1.02, m => { sent.Add((BuildingStateMsg)m); return true; }));
            Assert.True(sender.Update(b, 1.06, m => { sent.Add((BuildingStateMsg)m); return true; }));
            Assert.False(sent[1].Full);

            // Discrete change (keypad locked) goes out immediately even within MotionInterval
            b.KeypadOwned = true;
            b.KeypadLocked = true;
            b.KeypadCode = 12345;
            Assert.True(sender.Update(b, 1.07, m => { sent.Add((BuildingStateMsg)m); return true; }));
            Assert.Equal(3, sender.Sent);
        }

        static MirrorObservation ObsWithMainDoor(bool open)
        {
            var obs = new MirrorObservation();
            obs.Actual.Doors[RequestValidator.MainDoor] = new DoorState(open, false);
            return obs;
        }

        static RequestContext GuardCtx(Vec3 head)
        {
            return new RequestContext { Live = true, GuardMode = true, HasGuardHead = true, GuardHead = head, LocationCount = 16 };
        }

        [Fact]
        public void Guard_elevator_and_keypad_requests_are_validated()
        {
            var v = new RequestValidator();
            var g = new GuardWorldState();
            var b = new BuildingState
            {
                ElevatorPresent = true,
                ElevatorInteractive = true,
                ElevatorFloor = 8,
                ElevatorTargetFloor = 8,
                ElevatorY = BuildingState.ElevatorFloorY(8),
                KeypadOwned = true,
                KeypadLocked = false,
                KeypadCode = 54321,
            };
            MirrorObservation obs = ObsWithMainDoor(false);
            Vec3 hallway = new Vec3(-25.5f, b.ElevatorY, -6.3f);
            Vec3 cabin = new Vec3(-27.85f, b.ElevatorY, -6.29f);

            // Call elevator from hallway
            Assert.True(v.Validate(new RequestMsg { Action = RemoteAction.ElevatorCall, Light = 1 }, obs, GuardCtx(hallway), 1, g, b).Accepted);
            Assert.Equal(RequestReason.AlreadyDone, v.Validate(new RequestMsg { Action = RemoteAction.ElevatorCall, Light = 8 }, obs, GuardCtx(hallway), 1, g, b).Reason);
            Assert.Equal(RequestReason.UnknownTarget, v.Validate(new RequestMsg { Action = RemoteAction.ElevatorCall, Light = 4 }, obs, GuardCtx(hallway), 1, g, b).Reason);

            // Ride requires standing inside cabin
            Assert.Equal(RequestReason.TooFar, v.Validate(new RequestMsg { Action = RemoteAction.ElevatorRide, Light = 1 }, obs, GuardCtx(hallway), 1, g, b).Reason);
            Assert.True(v.Validate(new RequestMsg { Action = RemoteAction.ElevatorRide, Light = 1 }, obs, GuardCtx(cabin), 1, g, b).Accepted);

            b.ElevatorMoving = true;
            Assert.Equal(RequestReason.Busy, v.Validate(new RequestMsg { Action = RemoteAction.ElevatorCall, Light = 1 }, obs, GuardCtx(hallway), 1, g, b).Reason);
            b.ElevatorMoving = false;
            b.ElevatorInteractive = false;
            Assert.Equal(RequestReason.Disabled, v.Validate(new RequestMsg { Action = RemoteAction.ElevatorCall, Light = 1 }, obs, GuardCtx(hallway), 1, g, b).Reason);
            Assert.Equal(RequestReason.Disabled, v.Validate(new RequestMsg { Action = RemoteAction.ElevatorRide, Light = 1 }, obs, GuardCtx(cabin), 1, g, b).Reason);

            // Keypad lock requires closed main door and matching code
            Assert.True(v.Validate(new RequestMsg { Action = RemoteAction.KeypadLock, Light = 54321 }, obs, GuardCtx(hallway), 1, g, b).Accepted);
            Assert.Equal(RequestReason.Failed, v.Validate(new RequestMsg { Action = RemoteAction.KeypadLock, Light = 11111 }, obs, GuardCtx(hallway), 1, g, b).Reason);
            Assert.Equal(RequestReason.DoorOpen, v.Validate(new RequestMsg { Action = RemoteAction.KeypadLock, Light = 54321 }, ObsWithMainDoor(true), GuardCtx(hallway), 1, g, b).Reason);
            b.KeypadLocked = true;
            Assert.Equal(RequestReason.AlreadyDone, v.Validate(new RequestMsg { Action = RemoteAction.KeypadLock, Light = 54321 }, obs, GuardCtx(hallway), 1, g, b).Reason);
        }

        [Fact]
        public void Guard_router_and_remote_vpn_requests_are_validated()
        {
            var v = new RequestValidator();
            var g = new GuardWorldState();
            g.Sensors.Add(new GuardSensor { Slot = 0, Where = SensorWhere.Home });
            var b = new BuildingState { RouterOwned = true, RouterActive = false };
            b.Vpns.Add(new VpnInfo { Slot = 0, Level = 1, Where = VpnWhere.Home });
            b.Vpns.Add(new VpnInfo { Slot = 2, Level = 2, Where = VpnWhere.Hacker });
            MirrorObservation obs = ObsWithMainDoor(false);
            Vec3 pos = new Vec3(0f, 40f, 0f);

            // Router toggle works while off; restart needs router active
            Assert.True(v.Validate(new RequestMsg { Action = RemoteAction.RouterToggle }, obs, GuardCtx(pos), 1, g, b).Accepted);
            Assert.Equal(RequestReason.AlreadyDone, v.Validate(new RequestMsg { Action = RemoteAction.RouterRestart }, obs, GuardCtx(pos), 1, g, b).Reason);
            b.RouterActive = true;
            Assert.True(v.Validate(new RequestMsg { Action = RemoteAction.RouterRestart }, obs, GuardCtx(pos), 1, g, b).Accepted);
            b.RouterLocked = true;
            Assert.Equal(RequestReason.Busy, v.Validate(new RequestMsg { Action = RemoteAction.RouterToggle }, obs, GuardCtx(pos), 1, g, b).Reason);
            Assert.Equal(RequestReason.Busy, v.Validate(new RequestMsg { Action = RemoteAction.RouterRestart }, obs, GuardCtx(pos), 1, g, b).Reason);

            // VPN take, place and return; cannot carry both a sensor and a VPN
            Assert.True(v.Validate(new RequestMsg { Action = RemoteAction.VpnTake, Light = 0 }, obs, GuardCtx(pos), 1, g, b).Accepted);
            Assert.Equal(RequestReason.Taken, v.Validate(new RequestMsg { Action = RemoteAction.VpnTake, Light = 2 }, obs, GuardCtx(pos), 1, g, b).Reason);
            b.Vpns[0] = new VpnInfo { Slot = 0, Level = 1, Where = VpnWhere.Guard };
            Assert.Equal(RequestReason.Busy, v.Validate(new RequestMsg { Action = RemoteAction.SensorTake, Light = 0 }, obs, GuardCtx(pos), 1, g, b).Reason);
            Assert.True(v.Validate(new RequestMsg { Action = RemoteAction.VpnPlace, Light = 0, Pos = new Vec3(1f, 40f, 0f) }, obs, GuardCtx(pos), 1, g, b).Accepted);
            Assert.Equal(RequestReason.TooFar, v.Validate(new RequestMsg { Action = RemoteAction.VpnPlace, Light = 0, Pos = new Vec3(10f, 40f, 0f) }, obs, GuardCtx(pos), 1, g, b).Reason);
            Assert.True(v.Validate(new RequestMsg { Action = RemoteAction.VpnReturn, Light = 0 }, obs, GuardCtx(pos), 1, g, b).Accepted);
        }

        [Fact]
        public void Hacker_feed_names_wttg2plus_products_and_reports_building_events()
        {
            Assert.Equal("remote VPN level 2", HackerFeed.Product(7));
            Assert.Equal("remote VPN level 3", HackerFeed.Product(8));
            Assert.Equal("sulphur", HackerFeed.Product(9));
            Assert.Equal("router", HackerFeed.Product(10));
            Assert.Equal("tarot cards", HackerFeed.Product(11));
            Assert.Equal("surveillance camera", HackerFeed.Product(12));
            Assert.Equal("security keypad", HackerFeed.Product(13));
            Assert.Equal("strong flashlight", HackerFeed.Product(14));

            var feed = new HackerFeed();
            var b = new BuildingState();
            feed.OnBuilding(b);
            Assert.Empty(feed.Lines);

            b.KeypadOwned = true;
            b.KeypadCode = 7;
            feed.OnBuilding(b);
            Assert.Contains(feed.Lines, l => l.Text.Contains("00007"));

            b.KeypadLocked = true;
            b.RouterOwned = true;
            b.RouterJammed = true;
            feed.OnBuilding(b);
            Assert.Contains(feed.Lines, l => l.Text == "Keypad locked");
            Assert.Contains(feed.Lines, l => l.Text == "The router is jammed!" && l.Alert);
        }

        [Fact]
        public void Elevator_camera_does_not_alter_original_default_cameras()
        {
            Assert.Equal(27, CameraTable.Defaults().Count);
            AnchorSpec cam = CameraTable.ElevatorCamera(BuildingState.ElevatorFloorY(3), 3);
            Assert.Equal(CameraTable.ElevatorCameraName, cam.Name);
            Assert.Equal(CameraTable.PageFloors, cam.Page);
            Assert.Equal(3, cam.Floor);
        }

        [Fact]
        public void Anomalies_skip_and_void_targets_disabled_in_the_scene()
        {
            AnomalyCatalog cat = AnomalyCatalog.Default();
            var settings = new AnomalySettings { Variant = OperatorVariant.Anomalies, Difficulty = AnomalyDifficulty.Normal };
            var run = new AnomalyRun(settings, cat, 42);
            var events = new List<AnomalyEvent>();

            // Force coffeeTable active, then disable it (as WTTG2+ Christmas event does) -> run voids it
            bool coffeeActive = true;
            var w = new AnomalyWorld { Now = 100, TargetActive = k => k != "apartment.coffeetable" || coffeeActive };
            AnomalyInfo spawned = run.Force(AnomalyType.Missing, 0, "apartment.coffeetable", "", 1, 100, events);
            Assert.NotNull(spawned);
            events.Clear();
            run.Ack(spawned.Id, AckKind.Rendered, 101, events);

            coffeeActive = false;
            w.Now = 102;
            events.Clear();
            run.Tick(w, events);
            Assert.Contains(events, e => !e.IsSpawn && e.ClearId == spawned.Id && e.Cause == ClearCause.Void);
        }

        [Fact]
        public void Protocol_1_17_is_required_only_for_guard_mode_on_wttg2plus()
        {
            Assert.Equal(17, ProtocolInfo.RequiredGuestMinor(ModeId.Guard, false, true));
            Assert.Equal(8, ProtocolInfo.RequiredGuestMinor(ModeId.Guard, false, false));
            Assert.Equal(15, ProtocolInfo.RequiredGuestMinor(ModeId.Operator, false, true));
            Assert.Equal(16, ProtocolInfo.RequiredGuestMinor(ModeId.Director, false, true));

            var plusGuard = new HostHandshakeContext { GameBuildId = "b", PasswordHash = "", Mode = ModeId.Guard, Plus = true };
            Assert.Equal(RejectReason.ProtocolMismatch, Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Guard, ProtoMinor = 16 }, plusGuard).Reject);
            Assert.True(Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Guard, ProtoMinor = 17 }, plusGuard).Accepted);
        }
    }
}
