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
        var pin = GCHandle.Alloc(chars, GCHandleType.Pinned);
        try
        {
            Marshal.Copy(pointer, chars, 0, chars.Length);
            return Derive(chars, salt, iterations);
        }
        finally
        {
            Marshal.ZeroFreeGlobalAllocUnicode(pointer);
            Array.Clear(chars);
            pin.Free();
        }
    }

    internal static OwnPassword Make(ReadOnlySpan<char> secret)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Derive(secret, salt, Iterations);
        try { return new OwnPassword { Salt = Convert.ToBase64String(salt), Hash = Convert.ToBase64String(hash), Iterations = Iterations }; }
        finally { CryptographicOperations.ZeroMemory(hash); }
    }

    internal static bool Verify(ReadOnlySpan<char> typed, OwnPassword own)
    {
        byte[] salt, wanted;
        try { salt = Convert.FromBase64String(own.Salt); wanted = Convert.FromBase64String(own.Hash); }
        catch (FormatException) { return false; }
        if (salt.Length == 0 || wanted.Length == 0 || own.Iterations < 1) return false;
        var hash = Derive(typed, salt, own.Iterations);
        try { return CryptographicOperations.FixedTimeEquals(hash, wanted); }
        finally { CryptographicOperations.ZeroMemory(hash); }
    }

    private static byte[] Derive(ReadOnlySpan<char> secret, byte[] salt, int iterations)
    {
        var bytes = new byte[Encoding.UTF8.GetMaxByteCount(secret.Length)];
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var length = Encoding.UTF8.GetBytes(secret, bytes);
            return Rfc2898DeriveBytes.Pbkdf2(bytes.AsSpan(0, length), salt, iterations, HashAlgorithmName.SHA256, 32);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            pin.Free();
        }
    }
}

/// <summary>
/// A code to get back in when Belie's own password is forgotten. It is shown once, when the password is set, and only
/// its salted hash is kept, like the password's. It works once: using it removes the forgotten password.
/// </summary>
internal static class RecoveryCodes
{
    // Letters and digits that cannot be mistaken for one another when written down: no I, L, O or U.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int Length = 16;

    /// <summary>A new code, as XXXX-XXXX-XXXX-XXXX, and its hash to keep.</summary>
    public static (string Code, OwnPassword Hash) Make()
    {
        var chars = new char[Length];
        for (var i = 0; i < Length; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        var hash = OwnPasswords.Make(chars);
        var code = string.Join("-", Enumerable.Range(0, Length / 4).Select(group => new string(chars, group * 4, 4)));
        Array.Clear(chars);
        return (code, hash);
    }

    /// <summary>Whether a typed code is the one kept. Dashes, spaces and case do not matter, and O, I and L read as 0, 1 and 1.</summary>
    public static bool Verify(SecureString typed, OwnPassword kept)
    {
        var pointer = Marshal.SecureStringToGlobalAllocUnicode(typed);
        var chars = new char[typed.Length];
        var pin = GCHandle.Alloc(chars, GCHandleType.Pinned);
        try
        {
            Marshal.Copy(pointer, chars, 0, chars.Length);
            var length = Normalize(chars);
            return length == Length && OwnPasswords.Verify(chars.AsSpan(0, length), kept);
        }
        finally
        {
            Marshal.ZeroFreeGlobalAllocUnicode(pointer);
            Array.Clear(chars);
            pin.Free();
        }
    }

    /// <summary>Reads a code the way it may be typed back, in place. Returns how many characters are left.</summary>
    internal static int Normalize(Span<char> chars)
    {
        var length = 0;
        foreach (var raw in chars)
        {
            var c = char.ToUpperInvariant(raw);
            if (c is '-' or ' ' or '\t') continue;
            c = c switch { 'O' => '0', 'I' or 'L' => '1', _ => c };
            chars[length++] = c;
        }
        chars[length..].Clear();
        return length;
    }
}
