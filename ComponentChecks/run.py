import pathlib, re, subprocess, sys
root=pathlib.Path(__file__).resolve().parents[1]
cls=(root/'Source'/'DependencyBootstrap.Additions.cs').read_text(encoding='utf-8')
core=(root/'Source'/'DependencyBootstrap.cs').read_text(encoding='utf-8')
constants='\n'.join(x for x in cls.splitlines() if 'private const string Fps' in x)
parser=cls[cls.index('    internal static (string Url,string Sha) ParseFpsMetadata'):].rstrip()[:-1]
redirect=re.search(r'    internal static bool AllowedRedirect.*?\n    };',core,re.S).group()
generated=root/'ComponentChecks'/'Policy.Generated.cs'
generated.write_text('#nullable enable\nusing System.Text.Json;\nusing System.Text.RegularExpressions;\ninternal static class Policy {\n'+constants+'\n'+parser+redirect+'\n}\nstatic class ConflictValidator {internal static bool Match(string a,string b)=>a.Equals(b,StringComparison.OrdinalIgnoreCase);}\n',encoding='utf-8')
try:
    raise SystemExit(subprocess.call([sys.argv[1] if len(sys.argv)>1 else 'dotnet','run','--project',str(root/'ComponentChecks'/'ComponentChecks.csproj')]))
finally:
    generated.unlink(missing_ok=True)
