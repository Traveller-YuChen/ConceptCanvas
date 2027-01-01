from pathlib import Path
import zipfile,subprocess
src=Path('packsrc')
with zipfile.ZipFile('payload/Source.zip','w',compression=8) as z:
 for f in sorted(src.rglob('*')):
  if not f.is_file() or any(part.lower() in ('obj','bin') for part in f.relative_to(src).parts):continue
  z.write(f,f.relative_to(src).as_posix())
 z.writestr('BUILD.txt','Windows x64, .NET 8 WPF. Build with dotnet build ConceptCanvas/ConceptCanvas.csproj -c Release -p:InstallerBuild=true. MPL-2.0.')
P=Path('payload')
files=sorted(f.relative_to(P).as_posix() for f in P.rglob('*') if f.is_file())
Path('files.lst').write_text('\n'.join(files),encoding='utf8')
with open('cc.ddf','w',encoding='gbk') as f:
 f.write('.OPTION EXPLICIT\n.Set CabinetNameTemplate=cc.cab\n.Set DiskDirectoryTemplate=.\n.Set Cabinet=ON\n.Set Compress=ON\n.Set CompressionType=MSZIP\n.Set MaxDiskSize=0\n.Set MaxCabinetSize=0\n.Set MaxDiskFileCount=0\n.Set FolderSizeThreshold=10000000\n')
 for i,a in enumerate(files,1):
  f.write('"'+str(P/a)+'" F'+str(i)+'\n')
print(len(files))
