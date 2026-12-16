from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED, ZIP_STORED
import hashlib,shutil,re,sys

root=Path(__file__).resolve().parent
release=root/'release'
release.mkdir(exist_ok=True)
def digest(p):
    with p.open('rb') as f:return hashlib.file_digest(f,'sha256').hexdigest()
def pack(p,members,extra=()):
    with ZipFile(p,'w',ZIP_DEFLATED,compresslevel=5) as z:
        for path,name in members:z.write(path,name,compress_type=ZIP_STORED if path.suffix=='.exe' else ZIP_DEFLATED)
        for label,data in extra:z.writestr(label,data)
    with ZipFile(p) as z:
        assert z.testzip() is None and len(z.namelist())==len(set(z.namelist()))
        banned={'packet.dll','steam_api64.dll','wintun.dll','windivert64.sys','drswizzler.dll'}
        assert not {Path(n).name.lower() for n in z.namelist()}&banned
def tree(names):
    for folder in names:
        for p in sorted((root/folder).rglob('*')):
            rel=p.relative_to(root)
            if p.is_file() and not set(rel.parts)&{'bin','obj','__pycache__','.git','Art','Tools','ApprovedUi.zip','.gitignore','.gitattributes'}:
                assert not p.is_symlink() and not (p.suffix in ('.pfx','.key'))
                if p.suffix=='.pem':assert p.name=='UpdatePublicKey.pem' and 'PRIVATE KEY' not in p.read_text()
                yield p,rel.as_posix()
source=release/'EldenRing_R273.0.0_Source.zip'
pack(source,[*(tree(['Source','ApprovedWeb','deps','Licenses','UpdaterChecks','DiscoveryChecks','ComponentChecks','LaunchChecks','QuestChecks','HeroChecks','StatIntegrityChecks','QuestShareChecks','OverlayChecks','scripts','docs'])),
             *((root/n,n) for n in ['.gitignore','README.md','INSTALL.md','build.ps1','verify_bundle.py','package-update.py','CHANGELOG.md','pack-r273.py'])])
if len(sys.argv)>1 and sys.argv[1]=='source':
    print(digest(source));sys.exit()
exe=root/'publish/EldenRingLauncher.exe'
patch=release/'Launcher_Update_R273.zip'
patch271=release/'Launcher_Update_R273_from_R271.zip'
sha=digest(exe)
assert 'EXE SHA-256: '+sha in (root/'verify.log').read_text()
assert 'No embedded EasyTier Game' in (root/'verify.log').read_text()
setup='EldenRingLauncher_Setup.exe'
shutil.copyfile(exe,release/setup)
core=release/'EldenRing_R273.0.0_Windows_x64.zip'
for exe_path,dest in ((exe,core),):
    pack(dest,[(exe_path,setup),(root/'INSTALL.md','INSTALL.md'),*(tree(['Licenses']))],
        [('SHA256-Installer.txt',f'{digest(exe_path)}  {setup}\n')])
assert all(p.stat().st_size < exe.stat().st_size//3 for p in (patch,patch271)), 'expected a genuinely light update'
(release/'SHA256SUMS.txt').write_text(''.join(f'{digest(p)}  {p.name}\n' for p in (core,release/setup,source,patch,patch271)),encoding='ascii')
print((release/'SHA256SUMS.txt').read_text())
