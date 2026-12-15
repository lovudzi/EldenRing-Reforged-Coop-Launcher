using System.Buffers.Binary;
namespace EldenRingLauncher;

/// <summary>Scale a small, bundled PCM wave without changing Windows or game volume.</summary>
internal static class InterfaceAudioPcm {
    internal const int DefaultVolume=28;
    internal static int Volume(int level)=>Math.Clamp(level,0,100);
    internal static byte[] Scale(byte[] source,int volume){
        var b=source.AsSpan();
        if(b.Length is <46 or >32000||b.Length%2!=0||!b[..4].SequenceEqual("RIFF"u8)||!b.Slice(8,8).SequenceEqual("WAVEfmt "u8)||
            !b.Slice(36,4).SequenceEqual("data"u8)||BinaryPrimitives.ReadInt32LittleEndian(b[4..])!=b.Length-8||
            BinaryPrimitives.ReadInt32LittleEndian(b[16..])!=16||BinaryPrimitives.ReadInt32LittleEndian(b[20..])!=0x10001||
            BinaryPrimitives.ReadInt32LittleEndian(b[24..])!=24000||BinaryPrimitives.ReadInt32LittleEndian(b[28..])!=48000||
            BinaryPrimitives.ReadInt32LittleEndian(b[32..])!=0x100002||BinaryPrimitives.ReadInt32LittleEndian(b[40..])!=b.Length-44)
            throw new InvalidDataException("Пакет звуков интерфейса повреждён.");
        var copy=(byte[])source.Clone();
        int gain=Volume(volume);
        for(int i=44;i<copy.Length;i+=2){
            int original=BinaryPrimitives.ReadInt16LittleEndian(b[i..]);
            BinaryPrimitives.WriteInt16LittleEndian(copy.AsSpan(i),(short)(original*gain/100));
        }
        return copy;
    }
}
