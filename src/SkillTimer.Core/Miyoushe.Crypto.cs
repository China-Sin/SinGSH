using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SkillTimer.Core;

/// <summary>Windows DPAPI：只允许当前 Windows 用户解密。失败就报错，绝不退回明文。</summary>
internal static class Dpapi
{
    private const uint CryptProtectUiForbidden = 0x1;

    public static byte[] Protect(byte[] data)
    {
        var input = new DataBlob();
        var output = new DataBlob();
        var inputPtr = Marshal.AllocHGlobal(data.Length);

        try
        {
            Marshal.Copy(data, 0, inputPtr, data.Length);
            input.CbData = data.Length;
            input.PbData = inputPtr;

            if (!CryptProtectData(ref input, "SkillTimer Miyoushe", IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, CryptProtectUiForbidden, out output))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            var result = new byte[output.CbData];
            Marshal.Copy(output.PbData, result, 0, output.CbData);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(inputPtr);

            if (output.PbData != IntPtr.Zero)
            {
                LocalFree(output.PbData);
            }
        }
    }

    public static byte[] Unprotect(byte[] data)
    {
        var input = new DataBlob();
        var output = new DataBlob();
        var inputPtr = Marshal.AllocHGlobal(data.Length);

        try
        {
            Marshal.Copy(data, 0, inputPtr, data.Length);
            input.CbData = data.Length;
            input.PbData = inputPtr;

            if (!CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, CryptProtectUiForbidden, out output))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            var result = new byte[output.CbData];
            Marshal.Copy(output.PbData, result, 0, output.CbData);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(inputPtr);

            if (output.PbData != IntPtr.Zero)
            {
                LocalFree(output.PbData);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int CbData;
        public IntPtr PbData;
    }

    [DllImport("Crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string? description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        uint flags,
        out DataBlob dataOut);

    [DllImport("Crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        IntPtr description,
        IntPtr optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        uint flags,
        out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
