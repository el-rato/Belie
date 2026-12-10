using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using WallpaperProfiles.Models;

namespace WallpaperProfiles.Engine;

/// <summary>
/// A password set in Belie for its own lock screen. Only a salted PBKDF2-SHA256 hash is kept; the typed characters are
/// copied out of the SecureString just long enough to hash them and then wiped.
/// </summary>
internal static class OwnPasswords
{
    public const int Iterations = 210_000;
    public const int Shortest = 4;

    public static OwnPassword Make(SecureString password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Derive(password, salt, Iterations);
        try { return new OwnPassword { Salt = Convert.ToBase64String(salt), Hash = Convert.ToBase64String(hash), Iterations = Iterations }; }
        finally { CryptographicOperations.ZeroMemory(hash); }
    }

    public static bool Verify(SecureString typed, OwnPassword own)
    {
        byte[] salt, wanted;
        try { salt = Convert.FromBase64String(own.Salt); wanted = Convert.FromBase64String(own.Hash); }
        catch (FormatException) { return false; }
        if (salt.Length == 0 || wanted.Length == 0 || own.Iterations < 1) return false;
        var hash = Derive(typed, salt, own.Iterations);
        try { return CryptographicOperations.FixedTimeEquals(hash, wanted); }
        finally { CryptographicOperations.ZeroMemory(hash); }
    }

    /// <summary>Whether two typed passwords are the same, without either becoming a string.</summary>
    public static bool Same(SecureString first, SecureString second)
    {
        if (first.Length != second.Length) return false;
        var a = Marshal.SecureStringToGlobalAllocUnicode(first);
        var b = Marshal.SecureStringToGlobalAllocUnicode(second);
        try
        {
            var same = 0;
            for (var i = 0; i < first.Length; i++) same |= Marshal.ReadInt16(a, i * 2) ^ Marshal.ReadInt16(b, i * 2);
            return same == 0;
        }
        finally { Marshal.ZeroFreeGlobalAllocUnicode(a); Marshal.ZeroFreeGlobalAllocUnicode(b); }
    }

    private static byte[] Derive(SecureString password, byte[] salt, int iterations)
    {
        var pointer = Marshal.SecureStringToGlobalAllocUnicode(password);
        var chars = new char[password.Length];
        byte[]? bytes = null;
        var pin = GCHandle.Alloc(chars, GCHandleType.Pinned);
        try
        {
            Marshal.Copy(pointer, chars, 0, chars.Length);
            bytes = Encoding.UTF8.GetBytes(chars);
            return Rfc2898DeriveBytes.Pbkdf2(bytes, salt, iterations, HashAlgorithmName.SHA256, 32);
        }
        finally
        {
            Marshal.ZeroFreeGlobalAllocUnicode(pointer);
            Array.Clear(chars);
            pin.Free();
            if (bytes != null) CryptographicOperations.ZeroMemory(bytes);
        }
    }
}
