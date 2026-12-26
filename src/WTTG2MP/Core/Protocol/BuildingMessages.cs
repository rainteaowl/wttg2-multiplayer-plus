using System.IO;
using WTTG2MP.Core.State;

namespace WTTG2MP.Core.Protocol
{
    /// <summary>
    /// Host -> guest (WTTG2+ P1, protocol 1.17): the shared WTTG2+ building state (elevator, keypad, killed lights,
    /// physical items and remote VPNs). Sent after every Ready and whenever anything changes.
    /// </summary>
    public sealed class BuildingStateMsg : IMessage
    {
        public BuildingState State = new BuildingState();
        public bool Full;

        public MsgType Type { get { return MsgType.BuildingState; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Full);
            State.Write(w);
        }

        public void Read(BinaryReader r)
        {
            Full = r.ReadBoolean();
            State = new BuildingState();
            State.Read(r);
        }
    }
}
