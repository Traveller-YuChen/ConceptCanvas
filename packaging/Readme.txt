概念画布  ·  v0.07 体验版
Windows 10 / 11  x64

开始菜单或桌面打开「概念画布」。首次启动会自动打开《雾港来信》。
如果没有显示示例，可在应用里按 Ctrl+O 打开安装目录 Samples 下的画布，并先另存为自己的文件。

试着走一遍
1. 单击「沈岚」，在右栏查看来信，Ctrl+E 切换 Markdown 阅读和编辑。
2. 滚轮缩放，中键拖动平移。画面移远时，点「显示 → 显示全部元素」。
3. 选中左上角概念工具，在空白处单击，输入「失踪的父亲」并按 Enter。
4. 按住 Shift 从沈岚拖向新节点，输入「寻找」并按 Enter。双击连线可修改关系。
5. 打开「文件 → 画布另存为」，保存到自己的作品文件夹。之后用 Ctrl+S 保存。
6. Ctrl+Shift+O 打开作品文件夹，Ctrl+Shift+F 搜索。F1 可检索更多操作。

保存与备份
画布文件包含节点正文、表格与连线，图片以引用形式保存。备份时请同时复制文档和完整资源库。
遇到外部修改时，可以取消或另存副本。强制覆盖将丢失外部修改。
未保存的编辑不能依靠会话恢复。请及时保存。

默认位置
用户数据    %LOCALAPPDATA%\ConceptCanvas
示例副本    %LOCALAPPDATA%\ConceptCanvas\Examples
默认草稿    %LOCALAPPDATA%\ConceptCanvas\.runtime-data\default-storage
默认资源库  %LOCALAPPDATA%\ConceptCanvas\Resources
程序文件    %LOCALAPPDATA%\Programs\ConceptCanvas

卸载前请关闭程序。在 Windows 设置的「应用」中找到「概念画布」并卸载。卸载会保留用户数据。
安装目录里的 Samples 是原始样例，请勿把自己的文件保存到安装目录。
本版本自带运行库，不需要另外安装 .NET。体验版未做代码签名，请从可信来源获取。

项目主页  https://github.com/Traveller-YuChen/ConceptCanvas
应用源码随附 Source.zip，许可见 LICENSE.txt。Markdig 和 .NET 声明随程序附带。
