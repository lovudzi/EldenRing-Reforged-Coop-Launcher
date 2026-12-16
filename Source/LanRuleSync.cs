using System.Buffers.Binary;
using System.Security.Cryptography;

namespace EldenRingLauncher;

/// <summary>One exchange over a dedicated TCP stream. Only holders of a fresh out-of-band LAN invite may exchange rules.</summary>
internal static class LanRuleSync {
    internal const int KeySize=32,MaxPayload=8192;
    private const int ChallengeSize=32,TagSize=16,NonceSize=12;
    internal static string NewInvite()=>Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeySize)).TrimEnd('=').Replace('+','-').Replace('/','_');
    internal static bool TryInvite(string? text,out byte[] key) {
        key=[];
        if(text?.Trim() is not {Length:43} code||
           !code.All(c=>char.IsAsciiLetterOrDigit(c)||c is '-' or '_'))return false;
        Span<byte> bytes=stackalloc byte[KeySize];
        if(!Convert.TryFromBase64String(code.Replace('-','+').Replace('_','/')+"=",bytes,out int n)||n!=KeySize)return false;
        if(!Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_').Equals(code,StringComparison.Ordinal)) {
            CryptographicOperations.ZeroMemory(bytes);return false;
        }
        key=bytes.ToArray();
        CryptographicOperations.ZeroMemory(bytes);
        return true;
    }
    private static byte[] Derive(byte[] secret,byte[] server,byte[] client,byte purpose) {
        if(secret.Length!=KeySize)throw new IOException("LAN: некорректный ключ приглашения.");
        Span<byte> transcript=stackalloc byte[7+ChallengeSize*2];
        "ERRL01"u8.CopyTo(transcript);
        transcript[6]=purpose;
        server.CopyTo(transcript[7..]);
        client.CopyTo(transcript[(7+ChallengeSize)..]);
        return HMACSHA256.HashData(secret,transcript);
    }
    internal static async Task Host(Stream stream,byte[] invite,byte[] payload,CancellationToken ct) {
        if(payload.Length is <1 or >MaxPayload||invite.Length!=KeySize)throw new IOException("LAN: некорректные данные синхронизации.");
        byte[] server=RandomNumberGenerator.GetBytes(ChallengeSize),response=new byte[ChallengeSize+KeySize];
        await stream.WriteAsync(server,ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
        await stream.ReadExactlyAsync(response,ct).ConfigureAwait(false);
        var client=response[..ChallengeSize];
        var expected=Derive(invite,server,client,1);
        try {
            if(!CryptographicOperations.FixedTimeEquals(expected,response.AsSpan(ChallengeSize)))
                throw new IOException("LAN: ключ приглашения не совпадает.");
        }finally{CryptographicOperations.ZeroMemory(expected);}
        byte[] key=Derive(invite,server,client,2);
        try {
            byte[] frame=new byte[4+NonceSize+TagSize+payload.Length];
            BinaryPrimitives.WriteInt32BigEndian(frame,payload.Length);
            RandomNumberGenerator.Fill(frame.AsSpan(4,NonceSize));
            using var aes=new AesGcm(key,TagSize);
            aes.Encrypt(frame.AsSpan(4,NonceSize),payload,frame.AsSpan(4+NonceSize+TagSize),
                frame.AsSpan(4+NonceSize,TagSize),frame.AsSpan(0,4));
            await stream.WriteAsync(frame,ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }finally{CryptographicOperations.ZeroMemory(key);}
    }
    internal static async Task<byte[]> Guest(Stream stream,byte[] invite,CancellationToken ct,int limit=MaxPayload) {
        if(limit is <1 or >MaxPayload||invite.Length!=KeySize)throw new IOException("LAN: некорректный ключ приглашения.");
        byte[] server=new byte[ChallengeSize],client=RandomNumberGenerator.GetBytes(ChallengeSize);
        await stream.ReadExactlyAsync(server,ct).ConfigureAwait(false);
        byte[] proof=Derive(invite,server,client,1);
        try {
            await stream.WriteAsync(client,ct).ConfigureAwait(false);
            await stream.WriteAsync(proof,ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }finally{CryptographicOperations.ZeroMemory(proof);}
        byte[] hdr=new byte[4+NonceSize+TagSize];
        await stream.ReadExactlyAsync(hdr,ct).ConfigureAwait(false);
        int size=BinaryPrimitives.ReadInt32BigEndian(hdr);
        if(size<1||size>limit)throw new IOException("LAN: недопустимый размер правил.");
        byte[] cipher=new byte[size],plain=new byte[size],key=Derive(invite,server,client,2);
        try {
            await stream.ReadExactlyAsync(cipher,ct).ConfigureAwait(false);
            using var aes=new AesGcm(key,TagSize);
            aes.Decrypt(hdr.AsSpan(4,NonceSize),cipher,hdr.AsSpan(4+NonceSize,TagSize),plain,hdr.AsSpan(0,4));
            return plain;
        }catch(CryptographicException e) {
            CryptographicOperations.ZeroMemory(plain);
            throw new IOException("LAN: правила получены не от подтверждённого хоста.",e);
        }finally{CryptographicOperations.ZeroMemory(key);}
    }
}
