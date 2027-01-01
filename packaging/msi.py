import ctypes as c,uuid,os,sys
from pathlib import Path
ms=c.WinDLL('msi')
def call(n,*args):
 rc=getattr(ms,'Msi'+n)(*args)
 if rc:
  rec=ms.MsiGetLastErrorRecord(); buf=c.create_unicode_buffer(1024); size=c.c_uint(1024)
  if rec:ms.MsiFormatRecordW(0,rec,buf,c.byref(size))
  raise Exception(n,rc,buf.value,args)
def handle(n,*args):
 v=c.c_uint(); call(n,*args,c.byref(v));return v.value
def close(h):ms.MsiCloseHandle(h)
out='ConceptCanvas-0.07-win-x64.msi'
db=handle('OpenDatabaseW',out,c.c_void_p(3))
Path('cp.idt').write_bytes(b'\r\n\r\n936\t_ForceCodepage\r\n')
call('DatabaseImportW',db,str(Path.cwd()),'cp.idt')
def sql(s,*data):
 v=handle('DatabaseOpenViewW',db,s)
 r=ms.MsiCreateRecord(len(data))
 for i,x in enumerate(data,1):
  if x is None:continue
  if isinstance(x,int):call('RecordSetInteger',r,i,x)
  elif isinstance(x,Path):call('RecordSetStreamW',r,i,str(x.resolve()))
  else:call('RecordSetStringW',r,i,x)
 call('ViewExecute',v,r if data else 0)
 ms.MsiViewClose(v);close(v);close(r)
def guid(name):return '{'+str(uuid.uuid5(uuid.NAMESPACE_URL,'https://github.com/Traveller-YuChen/ConceptCanvas/'+name)).upper()+'}'
def table(name,cols,keys=1):
 cols=cols.split();fields=[a.split(':')[0] for a in cols]
 decl=[]
 for col in cols:
  a,t=col.split(':'); typ=t.strip('!')
  typ={'i':'SHORT','l':'LONG','b':'OBJECT'}.get(typ,'CHAR('+typ+')')
  decl.append(chr(96)+a+chr(96)+' '+typ+(' NOT NULL' if '!' in t else ''))
 qq=lambda fields:','.join(chr(96)+f+chr(96) for f in fields)
 sql('CREATE TABLE '+qq([name])+' ('+','.join(decl)+' PRIMARY KEY '+qq(fields[:keys])+')')
 def insert(*args):
  assert len(args)==len(fields),(name,args)
  sql('INSERT INTO '+qq([name])+' ('+qq(fields)+') VALUES ('+','.join('?' for _ in args)+')',*args)
 return insert
si=handle('GetSummaryInformationW',db,None,15)
for i,val in {1:936,2:'Installation Database',3:'ConceptCanvas v0.07',4:'ConceptCanvas',7:'x64;2052',9:'{'+str(uuid.uuid4()).upper()+'}',14:500,15:10,18:'ConceptCanvas Packaging'}.items():
 call('SummaryInfoSetPropertyW',si,i,2 if i==1 else 3 if type(val)==int else 30,val if type(val)==int else 0,None,val if type(val)==str else None)
call('SummaryInfoPersist',si);close(si)
prop=table('Property','Property:72! Value:0!')
for a,b in dict(ProductName='概念画布 ConceptCanvas',ProductVersion='0.7.0',ProductCode=guid('0.07-x64-sample-1'),UpgradeCode=guid('x64'),Manufacturer='ConceptCanvas',ProductLanguage='2052',ARPURLINFOABOUT='https://github.com/Traveller-YuChen/ConceptCanvas',ARPPRODUCTICON='Canvas.ico',ARPNOMODIFY='1',DefaultUIFont='Normal',INSTALLLEVEL='1').items():prop(a,b)
directory=table('Directory','Directory:72! Directory_Parent:72 DefaultDir:255!')
for d,p,f in [('TARGETDIR',None,'SourceDir'),('LocalAppDataFolder','TARGETDIR','.'),('Apps','LocalAppDataFolder','Programs'),('INSTALLDIR','Apps','CONCEP~1|ConceptCanvas'),('DesktopFolder','TARGETDIR','.'),('ProgramMenuFolder','TARGETDIR','.')]:directory(d,p,f)
feat=table('Feature','Feature:38! Feature_Parent:38 Title:64 Description:255 Display:i Level:i! Directory_:72 Attributes:i!')
feat('Main',None,'概念画布',None,1,1,'INSTALLDIR',0)
comp=table('Component','Component:72! ComponentId:38 Directory_:72! Attributes:i! Condition:255 KeyPath:72')
fc=table('FeatureComponents','Feature_:38! Component_:72!',2)
reg=table('Registry','Registry:72! Root:i! Key:255! Name:255 Value:0 Component_:72!')
file=table('File','File:72! Component_:72! FileName:255! FileSize:l! Version:72 Language:20 Attributes:i Sequence:i!')
media=table('Media','DiskId:i! LastSequence:i! DiskPrompt:64 Cabinet:255 VolumeLabel:32 Source:72')
icon=table('Icon','Name:72! Data:b!')
icon('Canvas.ico',Path('packsrc/ConceptCanvas/Resources/Icons/ConceptCanvas.ico'))
short=table('Shortcut','Shortcut:72! Directory_:72! Name:128! Component_:72! Target:72! Arguments:255 Description:255 Hotkey:i Icon_:72 IconIndex:i ShowCmd:i WkDir:72')
files=Path('files.lst').read_text(encoding='utf8').splitlines()
dirs={Path('.'):'INSTALLDIR'}
def folder(p):
 if p not in dirs:
  parent=folder(p.parent); n=len(dirs); dirs[p]='Dir'+str(n)
  directory(dirs[p],parent,'D%06d|%s'%(n,p.name))
 return dirs[p]
for i,path in enumerate(files,1):
 p=Path(path);f='F'+str(i); k='C'+str(i); r='R'+str(i)
 comp(k,guid('component/'+path),folder(p.parent),260,None,r)
 fc('Main',k)
 reg(r,1,r'Software\ConceptCanvas\Setup',f,'0.7.0',k)
 file(f,k,'F%06d|%s'%(i,p.name),(Path('payload')/p).stat().st_size,None,None,16384,i)
 if path=='ConceptCanvas.exe':
  for loc in ['DesktopFolder','ProgramMenuFolder']:
   short('Link'+loc,loc,'CCanvas|概念画布',k,'[#'+f+']',None,'打开概念画布',None,'Canvas.ico',0,1,'INSTALLDIR')
media(1,len(files),None,'#cc.cab',None,None)
sql('INSERT INTO '+chr(96)+'_Streams'+chr(96)+' ('+chr(96)+'Name'+chr(96)+','+chr(96)+'Data'+chr(96)+') VALUES (?,?)','cc.cab',Path('cc.cab'))
seq=table('InstallExecuteSequence','Action:72! Condition:255 Sequence:i')
for n,a in [(700,'ValidateProductID'),(800,'CostInitialize'),(900,'FileCost'),(1000,'CostFinalize'),(1400,'InstallValidate'),(1500,'InstallInitialize'),(1600,'ProcessComponents'),(1700,'UnpublishFeatures'),(2600,'RemoveRegistryValues'),(3200,'RemoveShortcuts'),(3500,'RemoveFiles'),(3600,'RemoveFolders'),(3700,'CreateFolders'),(4000,'InstallFiles'),(4500,'CreateShortcuts'),(5000,'WriteRegistryValues'),(6000,'RegisterUser'),(6100,'RegisterProduct'),(6300,'PublishFeatures'),(6400,'PublishProduct'),(6600,'InstallFinalize')]:seq(a,None,n)
ui=table('InstallUISequence','Action:72! Condition:255 Sequence:i')
for n,a,cond in [(800,'CostInitialize',None),(900,'FileCost',None),(1000,'CostFinalize',None),(1200,'Welcome','NOT Installed'),(1250,'Maintenance','Installed AND NOT REMOVE'),(1300,'Progress',None),(1400,'ExecuteAction',None),(-1,'Done',None),(-2,'Stopped',None),(-3,'Failed',None)]:ui(a,cond,n)
style=table('TextStyle','TextStyle:72! FaceName:32! Size:i! Color:l StyleBits:i')
style('Normal','Microsoft YaHei UI',9,0x433021,0)
style('Title','Microsoft YaHei UI',15,0x433021,1)
style('Brand','Segoe UI',9,0x866916,1)
dialog=table('Dialog','Dialog:72! HCentering:i! VCentering:i! Width:i! Height:i! Attributes:l Title:128 Control_First:50! Control_Default:50 Control_Cancel:50')
ctl=table('Control','Dialog_:72! Control:50! Type:20! X:i! Y:i! Width:i! Height:i! Attributes:l Property:50 Text:0 Control_Next:50 Help:255',2)
evt=table('ControlEvent','Dialog_:72! Control_:50! Event:50! Argument:255! Condition:255 Ordering:i',5)
mapping=table('EventMapping','Dialog_:72! Control_:50! Event:50! Attribute:50!',3)
for name,title,body,button in [
 ('Welcome','安装概念画布','在画布上整理人物、地点与故事线索。首次打开时，可从《雾港来信》开始体验。|仅为当前用户安装，包含 .NET 桌面运行库。安装完成后，桌面和开始菜单会显示快捷方式。','安装'),
 ('Maintenance','卸载概念画布','请先关闭概念画布。卸载将移除程序和快捷方式。|你保存的作品、示例副本和资源库将保留在原位置。','卸载'),
 ('Progress','正在处理程序文件','正在更新本机的应用和快捷方式，请稍候。',None),
 ('Done','安装向导已完成','安装后，双击桌面上的「概念画布」即可开始。|按 F1 查看操作说明。若刚刚完成卸载，原有用户数据仍会保留。','完成'),
 ('Stopped','操作已取消','安装向导已退出。','关闭'),
 ('Failed','操作未完成','请关闭正在运行的概念画布，检查可用空间后再试。','关闭')]:
 cancel=name in ('Welcome','Maintenance')
 dialog(name,50,50,366,218,1 if not button else 7,'概念画布  ·  ConceptCanvas','Go' if button else 'Brand','Go' if button else None,'Cancel' if cancel else 'Go' if button else None)
 def ctrl(key,typ,x,y,w,h,txt,nxt=None,flags=3):ctl(name,key,typ,x,y,w,h,flags,None,txt,nxt,None)
 ctrl('Brand','Text',20,14,318,16,'{\\Brand}CONCEPT CANVAS     /     v0.07     ·     WINDOWS x64')
 ctrl('Heading','Text',20,37,324,29,'{\\Title}'+title)
 for j,line in enumerate(body.split('|')):ctrl('Line'+str(j),'Text',21,77+j*43,321,39,line)
 ctrl('Rule','Line',0,173,366,1,None)
 if button:
  ctrl('Go','PushButton',200 if cancel else 276,184,70,22,button,'Cancel' if cancel else 'Go')
  if name=='Maintenance':evt(name,'Go','[REMOVE]','ALL','1',1)
  evt(name,'Go','EndDialog','Return','1',2)
  if cancel:
   ctrl('Cancel','PushButton',276,184,70,22,'取消','Go')
   evt(name,'Cancel','EndDialog','Exit','1',1)
 else:
  ctrl('Bar','ProgressBar',21,126,323,12,None)
  mapping(name,'Bar','SetProgress','Progress')
call('DatabaseCommit',db);close(db)
print(out,Path(out).stat().st_size)
