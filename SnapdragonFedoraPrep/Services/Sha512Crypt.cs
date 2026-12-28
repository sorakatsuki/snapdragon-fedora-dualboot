// SPDX-License-Identifier: MIT
using System.Security.Cryptography;
using System.Text;

namespace SnapdragonFedoraPrep.Services;

/// <summary>
/// Pure managed clean-room implementation of Ulrich Drepper's SHA-512 crypt ($6$) specification
/// (Public Domain: https://www.akkadia.org/drepper/SHA-crypt.txt)
/// so Fedora Kickstart passwords can be hashed offline on Windows without WSL2.
/// Matches `openssl passwd -6 -salt &lt;salt&gt; &lt;password&gt;` byte-for-byte.
/// </summary>
public static class Sha512Crypt
{
    private const string Alphabet = "./0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";
    private const int DefaultRounds = 5000;

    public static string GenerateSalt(int length = 16)
    {
        var chars = new char[length];
        for (int i = 0; i < length; i++)
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return new string(chars);
    }

    public static string Hash(string password, string? salt = null, int rounds = DefaultRounds)
    {
        salt ??= GenerateSalt(16);
        if (salt.Length > 16) salt = salt[..16];
        rounds = Math.Clamp(rounds, 1000, 999999999);

        var key = Encoding.UTF8.GetBytes(password);
        var saltBytes = Encoding.UTF8.GetBytes(salt);
        int keyLen = key.Length;
        int saltLen = saltBytes.Length;

        // Steps 1-8: compute alternate digest B = SHA512(key + salt + key)
        byte[] alt;
        using (var ctxB = IncrementalHash.CreateHash(HashAlgorithmName.SHA512))
        {
            ctxB.AppendData(key);
            ctxB.AppendData(saltBytes);
            ctxB.AppendData(key);
            alt = ctxB.GetHashAndReset();
        }

        // Steps 1-12: compute digest A
        byte[] digestA;
        using (var ctxA = IncrementalHash.CreateHash(HashAlgorithmName.SHA512))
        {
            ctxA.AppendData(key);
            ctxA.AppendData(saltBytes);

            int cnt;
            for (cnt = keyLen; cnt > 64; cnt -= 64)
                ctxA.AppendData(alt);
            ctxA.AppendData(alt, 0, cnt);

            for (cnt = keyLen; cnt > 0; cnt >>= 1)
                ctxA.AppendData((cnt & 1) != 0 ? alt : key);

            digestA = ctxA.GetHashAndReset();
        }

        // Steps 13-15: compute byte sequence P
        byte[] tempP;
        using (var ctxP = IncrementalHash.CreateHash(HashAlgorithmName.SHA512))
        {
            for (int i = 0; i < keyLen; i++)
                ctxP.AppendData(key);
            tempP = ctxP.GetHashAndReset();
        }
        var pBytes = new byte[keyLen];
        for (int offset = 0; offset < keyLen; offset += 64)
            Buffer.BlockCopy(tempP, 0, pBytes, offset, Math.Min(64, keyLen - offset));

        // Steps 16-18: compute byte sequence S
        byte[] tempS;
        using (var ctxS = IncrementalHash.CreateHash(HashAlgorithmName.SHA512))
        {
            for (int i = 0; i < 16 + digestA[0]; i++)
                ctxS.AppendData(saltBytes);
            tempS = ctxS.GetHashAndReset();
        }
        var sBytes = new byte[saltLen];
        for (int offset = 0; offset < saltLen; offset += 64)
            Buffer.BlockCopy(tempS, 0, sBytes, offset, Math.Min(64, saltLen - offset));

        // Step 21: rounds loop
        byte[] current = digestA;
        using (var ctxC = IncrementalHash.CreateHash(HashAlgorithmName.SHA512))
        {
            for (int r = 0; r < rounds; r++)
            {
                if ((r & 1) != 0) ctxC.AppendData(pBytes);
                else ctxC.AppendData(current);

                if (r % 3 != 0) ctxC.AppendData(sBytes);
                if (r % 7 != 0) ctxC.AppendData(pBytes);

                if ((r & 1) != 0) ctxC.AppendData(current);
                else ctxC.AppendData(pBytes);

                current = ctxC.GetHashAndReset();
            }
        }

        // Step 22: encode using standard SHA-512 crypt permutation
        var sb = new StringBuilder(120);
        sb.Append("$6$");
        if (rounds != DefaultRounds)
            sb.Append($"rounds={rounds}$");
        sb.Append(salt);
        sb.Append('$');

        AppendB64(sb, current[0],  current[21], current[42], 4);
        AppendB64(sb, current[22], current[43], current[1],  4);
        AppendB64(sb, current[44], current[2],  current[23], 4);
        AppendB64(sb, current[3],  current[24], current[45], 4);
        AppendB64(sb, current[25], current[46], current[4],  4);
        AppendB64(sb, current[47], current[5],  current[26], 4);
        AppendB64(sb, current[6],  current[27], current[48], 4);
        AppendB64(sb, current[28], current[49], current[7],  4);
        AppendB64(sb, current[50], current[8],  current[29], 4);
        AppendB64(sb, current[9],  current[30], current[51], 4);
        AppendB64(sb, current[31], current[52], current[10], 4);
        AppendB64(sb, current[53], current[11], current[32], 4);
        AppendB64(sb, current[12], current[33], current[54], 4);
        AppendB64(sb, current[34], current[55], current[13], 4);
        AppendB64(sb, current[56], current[14], current[35], 4);
        AppendB64(sb, current[15], current[36], current[57], 4);
        AppendB64(sb, current[37], current[58], current[16], 4);
        AppendB64(sb, current[59], current[17], current[38], 4);
        AppendB64(sb, current[18], current[39], current[60], 4);
        AppendB64(sb, current[40], current[61], current[19], 4);
        AppendB64(sb, current[62], current[20], current[41], 4);
        AppendB64(sb, 0,           0,           current[63], 2);

        return sb.ToString();
    }

    private static void AppendB64(StringBuilder sb, byte b2, byte b1, byte b0, int n)
    {
        uint w = ((uint)b2 << 16) | ((uint)b1 << 8) | b0;
        while (n-- > 0)
        {
            sb.Append(Alphabet[(int)(w & 0x3F)]);
            w >>= 6;
        }
    }
}
