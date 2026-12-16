using System.Buffers.Binary;
using EldenRingLauncher;

static void Is(uint actual,uint expected,string tag) {
    if(actual!=expected)throw new Exception($"{tag}: got {actual:x}, expected {expected:x}");
}

var data=new byte[0x1B0];
var attributes=new uint[]{40,25,30,15,12,10,9,10};
void Put(int offset,uint value)=>BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset),value);
for(int i=0;i<attributes.Length;i++)Put(0x34+4*i,attributes[i]);
Put(0x54,0x11223344);
Put(0x58,0x12345678);
Put(0x5C,0x01020304);

// Synthetic non-zero fields expose regressions a normal all-zero fixture hides.
// Vectors independently produced with ER Save Manager's public player_data_hash.py.
Is(CharacterStatIntegrity.AttributeHash(data),0x1ffc0144,"Non-contiguous +0x5C word");
Is(CharacterStatIntegrity.ValueHash(data.AsSpan(0x34,36)),0x23bc0284,"Former contiguous slice does NOT agree");
Put(0x54,0);
Put(0x58,0);
Is(CharacterStatIntegrity.AttributeHash(data),0x1ffc0144,"Non-input fields are ignored");
Put(0x08,999);
Put(0x14,77);
Put(0x28,125);
Is(CharacterStatIntegrity.AttributeHash(data),0x1ffc0144,"Resource meters not in the inner attributes hash");
Is(CharacterStatIntegrity.AttributeHash(new byte[0x1B0]),0x00480002,"Zero vector");
Console.WriteLine("PASS: exact non-contiguous attribute hash; adjacent fields and resource meters excluded.");
