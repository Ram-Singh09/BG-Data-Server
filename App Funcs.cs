using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Buffers;
using System.Collections.Concurrent;

static class App_Func
{
    // other funcs
    public static bool Check_Password(string? Input_password, string Expected_password)
    {
        if (string.IsNullOrEmpty(Input_password))
            return false;

        // changes pointer, no alloc anywhere
        ReadOnlySpan<byte> Input_bytes = MemoryMarshal.AsBytes(Input_password.AsSpan());
        ReadOnlySpan<byte> Expected_bytes = MemoryMarshal.AsBytes(Expected_password.AsSpan());

        return CryptographicOperations.FixedTimeEquals(Input_bytes, Expected_bytes);
    }
    public static int Generate_Unique_Id(ConcurrentDictionary<int, User_Slot> Data_store)
    {
        int New_id;
        do
        {
            New_id = RandomNumberGenerator.GetInt32(100_000, 1_000_000);
        }
        while (Data_store.ContainsKey(New_id));

        return New_id;
    }

}