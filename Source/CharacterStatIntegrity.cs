namespace EldenRingLauncher;

internal static class CharacterStatIntegrity {
    // PlayerGameDataHash slot 1 is eight consecutive u32 attributes and one
    // NON-contiguous u32 at +0x5C. +0x54 and +0x58 are different fields.
    // Format documentation: https://elden-ring-save-manager.readthedocs.io/en/stable/technical/save-format/elden-ring/#playergamedatahash-0x80
    internal const int AttributeOffset=0x34;
    internal static uint AttributeHash(ReadOnlySpan<byte> playerGameData) {
        Span<byte> fields=stackalloc byte[36];
        playerGameData.Slice(AttributeOffset,32).CopyTo(fields);
        playerGameData.Slice(0x5C,4).CopyTo(fields[32..]);
        return ValueHash(fields);
    }
    internal static uint ValueHash(ReadOnlySpan<byte> input) {
        uint lo=1,hi=0;
        foreach(byte b in input){lo+=b;hi+=lo;}
        return unchecked(((lo%65521)|((hi%65521)<<16))*2);
    }
}
