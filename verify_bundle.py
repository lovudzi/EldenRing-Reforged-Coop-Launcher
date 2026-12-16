import hashlib, json, struct, sys, pathlib, zlib
exe=pathlib.Path(sys.argv[1])
d=exe.read_bytes()
def u16(i): return struct.unpack_from('<H',d,i)[0]
def u32(i): return struct.unpack_from('<I',d,i)[0]
def u64(i): return struct.unpack_from('<Q',d,i)[0]
assert d[:2]==b'MZ'
pe=u32(0x3c)
assert d[pe:pe+4]==b'PE\0\0'
assert u16(pe+4)==0x8664 and u16(pe+24)==0x20b and u16(pe+24+68)==2
magic=bytes.fromhex('8b1202b96a612038727b930214d7a03213f5b9e6efae3318ee3b2dce24b36aae')
where=d.index(magic)
header=u64(where-8)
assert header>where and header<len(d)
i=header
def read(fmt):
 global i
 value=struct.unpack_from(fmt,d,i)
 i+=struct.calcsize(fmt)
 return value[0] if len(value)==1 else value
def readstr():
 global i
 count=shift=0
 while True:
  b=d[i]; i+=1; count|=(b&127)<<shift
  if b<128:break
  shift+=7
  assert shift<=28
 s=d[i:i+count].decode()
 i+=count
 return s
major,minor,n=read('<III')
assert major>=6 and n>=100
ident=readstr()
deps_at,deps_size,cfg_at,cfg_size,flags=read('<QQQQQ')
entries={}
for _ in range(n):
 off,size,compressed,kind=read('<QQQB')
 name=readstr()
 assert name not in entries and off+(compressed or size)<=header
 entries[name]=(off,size,compressed)
def content(name):
 off,size,compressed=entries[name]
 data=d[off:off+(compressed or size)]
 out=zlib.decompress(data,-zlib.MAX_WBITS) if compressed else data
 assert len(out)==size
 return out
for name in ['System.Private.CoreLib.dll','System.Windows.Forms.dll',
             'EldenRingLauncher.dll','SoulsFormats.dll','ZstdNet.dll','libzstd.dll','EldenRingLauncher.runtimeconfig.json','EldenRingLauncher.deps.json']:
 assert name in entries, name+' is not in the bundle'
 if name.endswith('.dll'): assert content(name).startswith(b'MZ'),name
launcher=content('EldenRingLauncher.dll')
assert b'EldenRingLauncher.TalkParam.xml' in launcher
assert b'EldenRingLauncher.Tools.me3-windows-amd64.zip' in launcher
embedded=pathlib.Path(__file__).parent.joinpath('Source','Tools','me3-windows-amd64.zip').read_bytes()
assert hashlib.sha256(embedded).hexdigest()=='a8b693c574106f20532ab1e8b58b2452f37370679b938a884fe75f87f9b68c2b'
assert embedded in launcher, 'the pinned archive bytes must be embedded in the EXE'
print('Embedded ME3 0.13.0 archive matches the pinned SHA-256.')

assert b"EldenRingLauncher.Tools.EasyTierGame.zip" not in launcher
assert b"EldenRingLauncher.Tools.GbeWin64.dll" not in launcher
assert all(x not in entries for x in ('DrSwizzler.dll','Packet.dll','wintun.dll','WinDivert64.sys','steam_api64.dll','easytier-core.exe'))
assert b'EldenRingLauncher.UpdatePublicKey.pem' in launcher
assert pathlib.Path(__file__).parent.joinpath('Source/Definitions/UpdatePublicKey.pem').read_bytes() in launcher
assert pathlib.Path(__file__).parent.joinpath('Source/ApprovedUi.zip').read_bytes() in launcher
for pack in ('relic','parchment'):
 for cue in ('startup','tap','confirm','hover','modal','tab'):
  assert pathlib.Path(__file__).parent.joinpath('Source','Audio',pack+'-'+cue+'.wav').read_bytes() in launcher
print('Embedded UI and WAV files verified. No embedded EasyTier Game or gbe_fork archive.')
if len(sys.argv)>3 and sys.argv[3]=='--overlay':
 presentmon=pathlib.Path(__file__).parent.joinpath('Source','Tools','PresentMon-x64.exe').read_bytes()
 assert hashlib.sha256(presentmon).hexdigest()=='364e5d98d4d134bd54dd25c22ed2ca2f4883f8bc3ed6502bee0c151e3436d30c'
 assert b'EldenRingLauncher.Tools.PresentMon.exe' in launcher and presentmon in launcher
 assert struct.unpack_from('<H',presentmon,struct.unpack_from('<I',presentmon,60)[0]+4)[0]==0x8664
 print('Official Intel PresentMon v2.3.1 x64 binary verified inside setup.')
 
cfg=json.loads(content('EldenRingLauncher.runtimeconfig.json'))['runtimeOptions']
assert 'framework' not in cfg and 'frameworks' not in cfg
fx={x['name']:x['version'] for x in cfg['includedFrameworks']}
assert fx['Microsoft.NETCore.App'].startswith('8.0.') and fx['Microsoft.WindowsDesktop.App']==fx['Microsoft.NETCore.App']
print(f'{exe.name}: PE32+ Windows GUI x64, bundle format {major}.{minor}, {n} files embedded.')
print(f'Included frameworks: {fx}. No shared framework requirement.')
host=pathlib.Path(sys.argv[2]).read_bytes()
def code_section(blob):
 pe=struct.unpack_from('<I',blob,60)[0]
 n,=struct.unpack_from('<H',blob,pe+6)
 opts,=struct.unpack_from('<H',blob,pe+20)
 off=pe+24+opts
 for i in range(n):
  sec=off+40*i
  if blob[sec:sec+8].rstrip(b'\0')==b'.text':
   size,raw=struct.unpack_from('<II',blob,sec+16)
   return blob[raw:raw+size]
 raise RuntimeError('No native code section')
assert code_section(d)==code_section(host),'apphost machine code does not match SDK singlefilehost'
zstd=content('libzstd.dll')
assert struct.unpack_from('<H',zstd,struct.unpack_from('<I',zstd,60)[0]+4)[0]==0x8664
print('Microsoft SDK singlefilehost native code matched; WinForms, SoulsFormats, ZstdNet, x64 libzstd and embedded TalkParam schema verified.')
print(f'EXE SHA-256: {hashlib.sha256(d).hexdigest()}')
