// Host-side unit tests for the OSBKT IPC ACL wrappers (Card 3.1, Phase 3C).
//
// Exercises the REAL wrapper code (Syscall.Ipc.cs GrantTopicPermission /
// RevokeTopicPermission) and the REAL Invoke register mapping (Syscall.cs).
// The freestanding osb_syscall gate is intercepted by Syscall.TestInvokeHook
// (a test-only seam, null in production), so the exact (RAX, RDI, RSI, RDX,
// RCX) register contract is asserted without a ring-3 runtime.
using System;
using OsbKT;

namespace OsbKT.Unit;

internal static class Program
{
    private static int failures;
    private static ulong capRax, capA1, capA2, capA3, capA4;
    private static ulong retStatus;

    private static void Check(bool ok, string name)
    {
        if (ok) Console.WriteLine($"PASS: {name}");
        else { failures++; Console.WriteLine($"FAIL: {name}"); }
    }

    public static int Main()
    {
        // Install the test seam: capture registers, return a canned status.
        Syscall.TestInvokeHook = (rax, a1, a2, a3, a4) =>
        {
            capRax = rax; capA1 = a1; capA2 = a2; capA3 = a3; capA4 = a4;
            return retStatus;
        };

        // ---- Grant register mapping ----
        retStatus = 0;
        const ulong topic = 0x1122334455667788UL;
        const ulong pid   = 0x99AABBCCDDEEFF00UL;
        long r = Syscall.GrantTopicPermission(topic, pid, Syscall.AclPublish | Syscall.AclSubscribe);
        Check(r == 0, "Grant: Ok status returned");
        Check(capRax == ((0x8BUL << 8) | 0), "Grant: RAX = AH(8Bh)<<8 | AL(0)");
        Check(capA1 == topic, "Grant: RDI = topic handle (u64, full 64-bit)");
        Check(capA2 == pid, "Grant: RSI = target PID (u64, full 64-bit)");
        Check(capA3 == (ulong)(Syscall.AclPublish | Syscall.AclSubscribe), "Grant: RDX = permission mask (u32)");
        Check(capA4 == 0, "Grant: RCX = 0");

        // ---- Revoke register mapping ----
        retStatus = 0;
        long r2 = Syscall.RevokeTopicPermission(0x0102030405060708UL, 0x1112131415161718UL, Syscall.AclSubscribe);
        Check(r2 == 0, "Revoke: Ok status returned");
        Check(capRax == ((0x8BUL << 8) | 1), "Revoke: RAX = AH(8Bh)<<8 | AL(1)");
        Check(capA1 == 0x0102030405060708UL && capA2 == 0x1112131415161718UL, "Revoke: RDI/RSI carry u64 handle/PID");
        Check(capA3 == (ulong)Syscall.AclSubscribe, "Revoke: RDX = mask");

        // ---- Permission-bit constants ----
        Check(Syscall.AclPublish == 0x1 && Syscall.AclSubscribe == 0x2, "constants: Publish=bit0, Subscribe=bit1");

        // ---- Kernel status propagation (negatives are NOT turned into success) ----
        retStatus = unchecked((ulong)(long)-6); // ENOMEM
        Check(Syscall.GrantTopicPermission(1, 2, 1) == -6, "Grant: negative status (-6) propagated");
        retStatus = unchecked((ulong)(long)-3); // EACCES
        Check(Syscall.RevokeTopicPermission(1, 2, 1) == -3, "Revoke: negative status (-3) propagated");
        retStatus = unchecked((ulong)(long)-4); // ENOENT
        Check(Syscall.GrantTopicPermission(1, 2, 1) == -4, "Grant: negative status (-4) propagated");

        // ---- Invalid arguments are passed through, not silently masked ----
        retStatus = 0;
        Syscall.GrantTopicPermission(1, 2, 0xFFFFFFFFu);
        Check(capA3 == 0xFFFFFFFFu, "Grant: full u32 mask passed through unchanged (kernel decides EINVAL)");
        retStatus = 0;
        Syscall.RevokeTopicPermission(1, 2, 0xFFFFFFFFu);
        Check(capA3 == 0xFFFFFFFFu, "Revoke: full u32 mask passed through unchanged");

        // ---- Zero status is Ok ----
        retStatus = 0;
        Check(Syscall.GrantTopicPermission(0, 0, 0) == 0, "Grant: zero mask / zero args -> Ok status passthrough");

        Console.WriteLine();
        if (failures == 0) { Console.WriteLine("ALL TESTS PASSED"); return 0; }
        Console.WriteLine($"{failures} TEST(S) FAILED");
        return 1;
    }
}