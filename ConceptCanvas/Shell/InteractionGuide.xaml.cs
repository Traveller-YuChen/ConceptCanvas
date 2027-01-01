using System.Windows;
using System.Windows.Controls;

namespace ConceptCanvas.Shell;

public partial class InteractionGuide : UserControl
{
    private sealed record Entry(string Group, string Action, string Gesture, string Heading = "")
    {
        public Visibility HeadingVisibility => Heading.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static readonly Entry[] Actions =
    {
        new("快速上手", "1　找一张画布", "Ctrl+O 打开 .ccanvas，或 Ctrl+N 选择画布"),
        new("快速上手", "2　先看人物设定", "单击概念框，在右栏查看正文。Ctrl+E 切换阅读和编辑"),
        new("快速上手", "3　写下新线索", "点左上角概念工具，再点空白处。输入标题后按 Enter"),
        new("快速上手", "4　连接两个人物", "按住 Shift 从一个节点拖到另一个，填写关系后按 Enter"),
        new("快速上手", "5　找回画面", "滚轮缩放，中键拖动平移。找不到节点时用显示 → 显示全部元素"),
        new("快速上手", "6　保留自己的版本", "文件 → 画布另存为，选新文件名。之后按 Ctrl+S 保存"),
        new("快速上手", "7　检索整部作品", "Ctrl+Shift+O 打开资料夹，Ctrl+Shift+F 搜索，按 Enter"),
        new("快速上手", "查看其他操作", "在上方搜索“表格”“撤销”或快捷键。按 F1 收起"),
        new("文件与保存", "新建画布或文本", "Ctrl+N 或 Ctrl+T。选择类型后按 Enter。独立草稿默认扩展名为 .md"),
        new("文件与保存", "打开已有作品", "Ctrl+O。画布使用 .ccanvas，节点正文随画布保存"),
        new("文件与保存", "保存当前标签", "Ctrl+S。新画布首次保存要选位置；项目栏新建的文件已在指定目录"),
        new("文件与保存", "保留原图，复制后继续编辑", "文件 → 画布另存为。选新路径后，当前标签会切换到新文件"),
        new("文件与保存", "关闭与退出", "Ctrl+W 关闭当前页。有改动时逐页确认，取消不会撤回前面已经完成的保存"),
        new("文件与保存", "跳过会话恢复", "启动时按住 Shift。正常退出可记录已保存文件与资料夹，未保存的草稿不会自动恢复"),
        new("文件与保存", "回到主页", "Alt+Home 或 文件 → 返回主页"),
        new("保存冲突", "其他程序改写或移走了文件", "先取消可保留编辑。打开外部版本对照前，建议另存副本"),
        new("保存冲突", "另存副本，保留当前标签", "选择新文件名。原标签路径和未保存状态不变，关闭或退出也会暂停"),
        new("保存冲突", "强制覆盖或重新创建", "再次确认后才写入。外部修改将丢失，期间再次变化会重新提示"),
        new("保存冲突", "只读、占用或原目录不可用", "解除占用或恢复目录后重试。不要删除原文件"),
        new("文件与保存", "旧版画布另存", "v1 保存后升级到 v2，旧程序不能打开。要保留原文件，请先用画布另存为。"),
        new("存储与备份", "查找新建文本的默认目录", "设置 → 资源管理器 → 存储位置。项目栏里直接建立的文件仍保存在所选目录"),
        new("存储与备份", "源码版数据放在哪里", "项目文件旁的 .runtime-data 保存草稿、会话、浏览偏好和默认资源库 Resources。清理仓库前请备份整个目录"),
        new("存储与备份", "便携版数据放在哪里", "程序旁的 Data 保存默认资源库、示例副本和草稿。删除解压目录也会删除这些文件"),
        new("存储与备份", "连接旧版资源库", "设置 → 资源管理器 → 连接旧版资源库。仅检测到旧目录时显示。确认后重启，不移动文件"),
        new("存储与备份", "把资源库搬到其他盘", "先退出程序，完整复制原库（包括隐藏的 .conceptcanvas），再用“选择资源库”选中复制后的根目录，重启并检查图片"),
        new("存储与备份", "切换资源库后图片找不到", "检查当前库路径。切换只改位置，不会合并或搬运文件。可重新选择原库并重启"),
        new("存储与备份", "删除、升级或换电脑前", "另行备份项目文件夹、程序旁的 Data 和外部资源库。仅复制 .ccanvas 不包含图片原件"),
        new("项目与搜索", "打开或切换资料夹", "Ctrl+Shift+O。切换目录会保留打开的标签和编辑内容"),
        new("项目与搜索", "显示或隐藏项目树", "Ctrl+B 或点击左侧“项目”。外部改动后点目录刷新，已打开的正文不会被重新载入"),
        new("项目与搜索", "新建文件或文件夹", "在项目栏选择目标目录，点新建按钮或右键操作。按 Enter 确认、Esc 放弃。文本可用 .md、.txt、.log"),
        new("项目与搜索", "重命名、移动与复制", "右键项目。目标限当前资料夹。移动同步标签路径，复制只取已保存版本"),
        new("项目与搜索", "恢复移入回收站的项目", "先关闭相关标签再删除。在项目的“概念画布回收站”内右键选择“移动到…”"),
        new("项目与搜索", "搜索整部作品", "Ctrl+Shift+F，输入关键词并按 Enter。检索文件名、节点、正文、关系与文本行，最多显示 200 条"),
        new("项目与搜索", "搜索不到新内容", "先确认文件位于当前资料夹且已在磁盘创建。已有文件优先搜索打开的编辑内容"),
        new("项目与搜索", "跳到结果与清空搜索", "单击结果，或在搜索框按 ↓ 再按 Enter。按 Esc 清空查询"),
        new("项目与搜索", "区分同名连线", "同方向、同端点的同名关系分为 1/2、2/2。目标变化时重新搜索，避免跳错"),
        new("项目与搜索", "移动画布后核对图片引用", "移动成功后自动更新登记路径。若提示索引未同步，从新位置重新打开受影响的画布"),
        new("标签与窗口", "切换标签", "Ctrl+Tab 向后循环，Ctrl+Shift+Tab 向前循环。标签栏上 Ctrl+滚轮切换相邻标签"),
        new("标签与窗口", "多行标签", "Ctrl+Shift+M 切换单行和多行。滚轮浏览被遮挡的行"),
        new("标签与窗口", "固定、排序和关闭", "单击图钉切换固定。拖动标签调整组内顺序。中键单击标签或点 × 关闭"),
        new("标签与窗口", "查看与复制完整路径", "悬停在文件标签上，点击 Copy Path"),
        new("标签与窗口", "分离独立文本窗口", "把文本标签拖出标签栏。独立窗口中 Ctrl+S 保存，Ctrl+W 关闭"),
        new("标签与窗口", "将文本停靠回来", "拖动独立窗口标题栏到主标签栏，或点“停靠”"),
        new("标签与窗口", "移动资源管理器", "拖动资源标题或标签至左右边缘、主标签栏或窗口中央。也可用侧栏的 ⋯ 选择位置，Esc 取消拖动"),
        new("标签与窗口", "调整侧栏", "拖动分隔线改变宽度，双击恢复默认宽度。显示 → 显示节点正文栏可找回右栏"),
        new("画布与选择", "更换放置工具", "点左上角箭头选择概念、图片或表格。左侧主按钮控制是否进入放置状态"),
        new("画布与选择", "连续放置多个元素", "展开添加选项，用最右侧按钮切换单次或连续。单击空白处放置，Esc 或右键退出"),
        new("画布与选择", "平移而不丢选择", "按住中键拖动。未选工具时也可左键拖动空白处，默认会取消选择"),
        new("画布与选择", "放大或找回画面", "滚轮围绕指针缩放。点底部比例恢复 100%，显示 → 显示全部元素可找回画面"),
        new("画布与选择", "框选多个对象", "按住 Shift 从空白处拖出选框。包含元素中心或关系标签中心即选中"),
        new("画布与选择", "取消移动或缩放", "松开鼠标前按 Esc，恢复原位置、尺寸或视角"),
        new("画布与选择", "删除选中内容", "画布获得焦点后按 Delete 或退格。删除元素也会移除相关连线"),
        new("画布与选择", "调整拖动行为", "设置 → 工作区。可切换拖动起始阈值、空白平移取消选择和拖动时显示概念详情"),
        new("概念与关系", "编辑概念标题", "双击概念框，Enter 确认、Esc 取消标题输入。刚放置的节点会保留"),
        new("概念与关系", "查看和编辑正文", "单击概念框，在右栏输入。Ctrl+E 切换 Markdown 阅读和编辑，阅读时按 Esc 返回编辑"),
        new("概念与关系", "拖动后右栏没有跟随", "默认只移动元素，单击概念框查看正文。可在设置 → 工作区开启拖动跟随"),
        new("概念与关系", "连接两个元素", "按住 Shift 从起点拖到终点，输入关系名或选预设，Enter 确认、Esc 放弃。表格从外框起拖"),
        new("概念与关系", "同一对元素建立多条关系", "重复拖动即可。同方向、反方向和同名关系可以并存，不能连接自己"),
        new("概念与关系", "修改或单独删除连线", "双击连线编辑。单击线或标签选中，再按 Delete，只删除关系"),
        new("概念与关系", "切换标签时保留关系输入", "设置 → 工作区可调整。保存前请先确认或取消正在输入的关系"),
        new("撤销与历史", "撤销、重做画布操作", "Ctrl+Z 或 Ctrl+Y。先结束拖动、关系编辑或图片导入。标题和单元格输入时先处理当前编辑"),
        new("撤销与历史", "正文撤销的范围", "在正文里只能撤销当前节点的当前编辑组。要继续回退画布操作，先按 Esc 返回画布"),
        new("撤销与历史", "逐步撤销正文", "画布默认按组撤销正文。要逐步回退，在设置 → 工作区开启逐步撤销"),
        new("撤销与历史", "查看记录与容量", "点顶栏时钟。撤销栈和重做栈各默认 1000 步，设置 → 工作区可调。缩小容量会丢弃最远的记录"),
        new("撤销与历史", "保存后为什么不能继续撤销", "画布保存成功会清空撤销栈，保留已有的重做记录。关闭后历史不随文件保存"),
        new("撤销与历史", "资源页的撤销", "资源管理器有自己的操作记录。先把焦点移到资源列表，再按 Ctrl+Z 撤销或 Ctrl+Y 重做"),
        new("画布图片", "导入 PNG、JPEG 或 BMP", "从文件资源管理器拖入画布，同批可一次撤销"),
        new("画布图片", "等比调整当前图片大小", "拖动右下角手柄，或图片上 Ctrl+滚轮"),
        new("画布图片", "临时放大预览", "双击图片，按 Esc 关闭预览。"),
        new("画布图片", "撤销批量插图", "同一批插入可一次撤销。画布移除图片元素后，全局原图仍在资源库。"),
        new("画布表格", "提交当前单元格", "切格、退出编辑或保存时提交一次。编辑时可在单元格内撤销"),
        new("画布表格", "新建 3 × 3 表格", "展开添加工具，选择表格，点亮主按钮后单击空白处"),
        new("画布表格", "移动整表或连线", "拖外框，按住 Shift 拖动可连线"),
        new("画布表格", "编辑文字、前后切格", "双击单元格，Tab 或 Shift+Tab"),
        new("画布表格", "同时调整行高和列宽", "拖动内网格四角，对角固定"),
        new("画布表格", "同时追加一行一列", "单击外框右下角的加号"),
        new("画布表格", "调整列宽或行高", "拖网格线，包括最右和最下边界"),
        new("画布表格", "追加或插入、删除行列", "点外侧加号，或右键单元格"),
        new("画布表格", "退到选格、整表、取消选择", "逐次按 Esc"),
        new("画布表格", "复制或剪切单格，保留换行", "选格 Ctrl+C 或 Ctrl+X，目标格 Ctrl+V"),
        new("画布表格", "粘贴二维文本", "选格后 Ctrl+V"),
        new("画布表格", "复制整表到另一画布", "选中整表 Ctrl+C，目标画布空白处 Ctrl+V"),
        new("画布表格", "整表粘贴", "选中整表按 Ctrl+C，在目标画布空白处按 Ctrl+V。粘贴前把缩放调到至少 50%"),
        new("画布表格", "表格无法编辑或删除", "缩放低于 50% 时只允许移动表格。放大后再试"),
        new("文本编辑", "Markdown 阅读与编辑", "打开 .md 文件后按 Ctrl+E，或点击底部阅读 / 编辑。阅读时按 Esc 回到源码"),
        new("文本编辑", "跳到指定行", "Ctrl+G 或点底部行号。输入行号后 Enter 确认，Esc 取消。自动折行不计入行号"),
        new("文本编辑", "调整字号", "在文本中按 Ctrl+滚轮。显示菜单可恢复默认字号 16"),
        new("文本编辑", "选择和修改", "Ctrl+A 全选，Ctrl+Z 撤销，Ctrl+Y 重做。文本与画布各自维护编辑记录"),
        new("设置与帮助", "打开设置", "点顶栏齿轮。标签栏、文本布局与工作区选项只在本次运行生效。"),
        new("设置与帮助", "查找快捷键", "按 F1 输入 Ctrl+S 等组合键，也可以用空格分开关键词。按 Esc 关闭说明。"),
        new("资源浏览", "打开或召回资源管理器", "点击左侧“资源”。资源页只在一个位置显示，点侧栏 ⋯ 可以切换停靠位置"),
        new("资源浏览", "前进、后退与上一级", "Alt+← 后退，Alt+→ 前进，Alt+↑ 返回父目录，F5 刷新"),
        new("资源浏览", "直接输入路径", "Alt+D 编辑地址，Enter 进入，Esc 放弃。点面包屑中的省略号可展开被隐藏的上级目录"),
        new("资源浏览", "显示目录树", "查看 → 导航窗格。窄栏用“浏览目录…”，收起的按钮可在 ••• 里找"),
        new("资源浏览", "快速访问", "右键固定目录，拖动调整顺序。在设置 → 资源管理器里把最近访问数改为 0 可隐藏最近目录"),
        new("资源浏览", "切换缩略图与详细列表", "点“查看”选择大小或详细列表。Ctrl+滚轮调整缩略图大小"),
        new("资源浏览", "搜索资源", "资源页按 Ctrl+F。用“搜索选项”调整范围。Esc 清空关键词，再按 Esc 退出输入框，点“关闭搜索”结束"),
        new("资源浏览", "按标签和类型筛选", "筛选 → 按标签筛选。多选标签取交集。“清除路径”保留筛选，“清空筛选”移除条件"),
        new("资源浏览", "选择与预览", "Ctrl 点选、Shift 连选、Ctrl+A 全选。方向键移动，Home / End 跳到首尾。双击图片或按 Enter 预览"),
        new("资源操作", "新建目录或文档", "点“新建”选择子库、Markdown 或纯文本。Ctrl+Shift+N 新建子库，Enter 确认，Esc 取消"),
        new("资源操作", "重命名、复制、剪切和粘贴", "F2 重命名。Ctrl+C 复制，Ctrl+X 剪切，Ctrl+V 粘贴。输入文字时快捷键作用于输入框"),
        new("资源操作", "项目引用与全局原件", "项目库收录引用。项目间可以复制或剪切引用，跨全局库和项目库只允许复制。右键项目图片可定位全局原图"),
        new("资源操作", "插入画布", "右键图片 → 插入到画布，或拖动到画布标签上等待切换，再放到空白处。按 Esc 取消"),
        new("资源操作", "标签与备注", "点“详细信息”，窄栏点“详情”。标签用 / 分层、逗号分隔。退出前点“保存属性”，星号表示仍有草稿"),
        new("资源操作", "撤销或重做文件操作", "在资源列表按 Ctrl+Z 撤销，Ctrl+Y 或 Ctrl+Shift+Z 重做。••• 可查下一步操作。只记录支持回放的操作，最多 100 步"),
        new("资源操作", "资源撤销被阻止", "先关闭相关文档，保存待处理的属性。文件或引用在外部变化时，先核对当前状态"),
        new("导入与维护", "导入文件和文件夹", "点“导入”选择来源，也可从系统拖入。高级导入可以混选来源并调整目标位置与冲突处理"),
        new("导入与维护", "追踪导入批次", "导入 → 导入历史。双击批次查看明细、定位或重试。取消时保留已完成项"),
        new("导入与维护", "整理待整理目录", "把暂存原图剪切到全局目录。进入待整理后点 ••• → 整理暂存批次"),
        new("导入与维护", "扫描重复图片", "点 ••• → 扫描当前位置或扫描全局库。扫描结束后用 ••• → 重复资源查看"),
        new("导入与维护", "合并与忽略", "在重复组选择保留项，核对引用后再合并，不能一键撤销。用 ••• → 已忽略记录恢复检测"),
        new("导入与维护", "删除与恢复", "全局库删除原件前先核对引用，在资源回收站恢复。项目库删除只移除引用，和项目文件树的回收站分开"),
        new("导入与维护", "历史版本与文件修复", "从“历史版本”恢复或另存旧版。缺图时在回收站检查文件与索引，按提示选择匹配的原图修复"),
        new("导入与维护", "定时任务与通知", "设置 → 资源管理器 → 定时任务与执行历史。应用关闭后不执行任务。点顶栏铃铛查看异常和清理预告"),
    };

    public event RoutedEventHandler? Dismissed;
    private string _category = Actions[0].Group;
    private double _categoryOffset;
    private bool _searching;

    public InteractionGuide()
    {
        InitializeComponent();
        Categories.ItemsSource = Actions.Select(item => item.Group).Distinct().ToArray();
        Categories.SelectedIndex = 0;
    }

    public void StartSearch()
    {
        Search.Clear();
        Search.Focus();
    }

    private void Dismiss(object sender, RoutedEventArgs e) => Dismissed?.Invoke(this, e);

    private void ClearSearch(object sender, RoutedEventArgs e) => StartSearch();

    private void CategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Categories.SelectedItem is not string category) return;
        if (category != _category) _categoryOffset = 0;
        _category = category;
        if (_searching) Search.Clear();
        else ShowCategory();
    }

    private void ShowCategory()
    {
        ShowEntries(_category, Actions.Where(entry => entry.Group == _category).ToList());
        ListScroll.ScrollToVerticalOffset(_categoryOffset);
    }

    private void ShowEntries(string title, List<Entry> entries)
    {
        SectionTitle.Text = title;
        ResultCount.Text = $"{entries.Count} 项";
        Empty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Entries.ItemsSource = entries;
    }

    private static string Normalize(string text) => text.Replace(" ", "").ToLowerInvariant();

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        string query = Normalize(Search.Text.Trim());
        Hint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = Search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (query.Length == 0)
        {
            if (!_searching) return;
            _searching = false;
            if (Categories.SelectedItem is null) Categories.SelectedItem = _category;
            else ShowCategory();
            return;
        }

        if (!_searching)
        {
            _categoryOffset = ListScroll.VerticalOffset;
            _searching = true;
            Categories.SelectedIndex = -1;
        }

        // Key combinations often appear inside a sentence. Do not match Ctrl+S inside Ctrl+Shift+F.
        bool MatchesKey(Entry entry)
        {
            var text = Normalize(entry.Gesture);
            int start = 0;
            while ((start = text.IndexOf(query, start, StringComparison.Ordinal)) >= 0)
            {
                int end = start + query.Length;
                if ((start == 0 || text[start - 1] != '+') &&
                    (end == text.Length || (!char.IsAsciiLetterOrDigit(text[end]) && text[end] != '+')))
                    return true;
                start++;
            }
            return false;
        }
        bool exact = query.Contains('+') && Actions.Any(MatchesKey);
        var terms = Search.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(Normalize).ToArray();
        var results = new List<Entry>();
        string previous = "";
        foreach (var entry in Actions)
        {
            var searchable = Normalize(entry.Group + entry.Action + entry.Gesture);
            if (exact ? !MatchesKey(entry) : !terms.All(term => searchable.Contains(term))) continue;
            results.Add(entry with { Heading = previous == entry.Group ? "" : entry.Group });
            previous = entry.Group;
        }
        ShowEntries("搜索结果", results);
        ListScroll.ScrollToTop();
    }
}
