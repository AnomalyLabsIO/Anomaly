using System.Runtime.InteropServices;
using Anomaly.Bootstrap;
using Xunit;

namespace Anomaly.Bootstrap.Tests;

public sealed class ClrEntryStubPreserverTests
{
    [Theory]
    [InlineData(0xE9, 0x5F)]
    [InlineData(0xE8, 0x5E)]
    public void Live_and_cold_fixup_precodes_are_recognized(int opcode, int tag) =>
        Assert.True(ClrEntryStubPreserver.IsFixupPrecode(new byte[] { (byte)opcode, 0x93, 0x0E, 0x16, 0, (byte)tag, 0, 0 }));

    [Theory]
    [InlineData(0xE9, 0x90)]
    [InlineData(0xFF, 0x5F)]
    [InlineData(0xE8, 0x5F)]
    public void Ordinary_native_entries_are_not_treated_as_clr_precodes(int opcode, int tag) =>
        Assert.False(ClrEntryStubPreserver.IsFixupPrecode(new byte[] { (byte)opcode, 0, 0, 0, 0, (byte)tag, 0, 0 }));

    [Fact]
    public void Captured_apply_and_change_source_descriptors_resolve_their_distinct_native_slots()
    {
        Assert.Equal(8, ClrEntryStubPreserver.NativeCodeSlotOffset(0x2020));
        Assert.Equal(16, ClrEntryStubPreserver.NativeCodeSlotOffset(0x2028));
    }

    [Theory]
    [InlineData(0x2000)]
    [InlineData(0x2030)]
    [InlineData(0x2025)]
    public void Unsupported_descriptor_layouts_are_rejected(int flags) =>
        Assert.Equal(-1, ClrEntryStubPreserver.NativeCodeSlotOffset((ushort)flags));

    [Fact]
    public void Incomplete_entry_bytes_are_not_treated_as_a_clr_stub() =>
        Assert.False(ClrEntryStubPreserver.IsFixupPrecode(new byte[] { 0xE9, 0, 0, 0, 0, 0x5F }));

    [Fact]
    public void A_stub_in_the_last_slot_of_a_mapped_page_is_followed_without_the_fixed_length_read()
    {
        // Two reserved pages, only the first one committed: the layout of a loader heap edge.
        IntPtr page = VirtualAlloc(IntPtr.Zero, (UIntPtr)0x2000, 0x2000 /* reserve */, 0x04);
        try
        {
            Assert.NotEqual(IntPtr.Zero, VirtualAlloc(page, (UIntPtr)0x1000, 0x1000 /* commit */, 0x04));
            IntPtr stub = page + 0x1000 - 16;
            IntPtr body = page + 0x100;
            Marshal.WriteByte(stub, 0xE9);
            Marshal.WriteInt32(stub + 1, (int)(body.ToInt64() - stub.ToInt64() - 5));

            Assert.Equal(body, ClrEntryStubPreserver.FollowStubs(stub, out bool walkable));
            Assert.False(walkable);
            Assert.Equal(body, ClrEntryStubPreserver.FollowStubs(body, out walkable));
            Assert.True(walkable);
        }
        finally
        {
            VirtualFree(page, UIntPtr.Zero, 0x8000 /* release */);
        }
    }

    [Fact]
    public void A_body_at_the_page_end_is_checked_after_the_last_hop_of_the_budget()
    {
        IntPtr page = VirtualAlloc(IntPtr.Zero, (UIntPtr)0x2000, 0x2000 /* reserve */, 0x04);
        try
        {
            Assert.NotEqual(IntPtr.Zero, VirtualAlloc(page, (UIntPtr)0x1000, 0x1000 /* commit */, 0x04));

            IntPtr body = page + 0x1000 - 16;
            Marshal.WriteByte(body, 0xC3);
            for (int i = 0; i < 8; i++)
            {
                IntPtr stub = page + 0x100 + i * 0x40;
                IntPtr next = i == 7 ? body : stub + 0x40;
                Marshal.WriteByte(stub, 0xE9);
                Marshal.WriteInt32(stub + 1, (int)(next.ToInt64() - stub.ToInt64() - 5));
            }

            Assert.Equal(body, ClrEntryStubPreserver.FollowStubs(page + 0x100, out bool walkable));
            Assert.False(walkable);
        }
        finally
        {
            VirtualFree(page, UIntPtr.Zero, 0x8000 /* release */);
        }
    }

    [Fact]
    public void A_chain_longer_than_the_hop_budget_is_not_walkable()
    {
        IntPtr page = VirtualAlloc(IntPtr.Zero, (UIntPtr)0x1000, 0x3000 /* reserve and commit */, 0x04);
        try
        {
            Assert.NotEqual(IntPtr.Zero, page);
            for (int i = 0; i < 12; i++)
            {
                IntPtr stub = page + i * 0x40;
                Marshal.WriteByte(stub, 0xE9);
                Marshal.WriteInt32(stub + 1, 0x40 - 5);
            }

            ClrEntryStubPreserver.FollowStubs(page, out bool walkable);
            Assert.False(walkable);
        }
        finally
        {
            VirtualFree(page, UIntPtr.Zero, 0x8000 /* release */);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAlloc(IntPtr address, UIntPtr size, uint type, uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFree(IntPtr address, UIntPtr size, uint type);
}
