using System.Net;
using System.Runtime.InteropServices;

namespace OcarinaNotes;

public static class LoopbackPeer
{
    const int InetFamily = 2;
    const int OwnerPidAll = 5;
    const int RowInts = 6;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sorted, int family, int tableClass, uint reserved);

    static int Port(uint raw) => (int)(((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF));

    public static int Pid(EndPoint? remote, int serverPort)
    {
        if (remote is not IPEndPoint { } peer)
            return 0;
        var size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, InetFamily, OwnerPidAll, 0);
        for (var attempt = 0; attempt < 3 && size > 0; attempt++)
        {
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                if (GetExtendedTcpTable(buffer, ref size, false, InetFamily, OwnerPidAll, 0) != 0)
                    continue;
                var count = Marshal.ReadInt32(buffer);
                for (var i = 0; i < count; i++)
                {
                    var row = buffer + 4 + i * RowInts * 4;
                    var localPort = Port((uint)Marshal.ReadInt32(row, 8));
                    var remotePort = Port((uint)Marshal.ReadInt32(row, 16));
                    if (localPort == peer.Port && remotePort == serverPort)
                        return Marshal.ReadInt32(row, 20);
                }
                return 0;
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        return 0;
    }
}
