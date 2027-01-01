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

        new("常用操作", "新建标签，默认选择文本", "Ctrl+T 或 Ctrl+N"),
        new("常用操作", "打开画布或文本文件", "Ctrl+O"),
        new("常用操作", "保存当前画布或文本", "Ctrl+S"),
        new("常用操作", "返回主页", "Alt+Home 或 文件 → 返回主页"),
        new("常用操作", "打开或收起操作说明", "F1 或 点击顶栏问号"),
        new("常用操作", "移动操作说明面板", "拖动面板标题栏"),

        new("资料目录", "正常退出后恢复目录和已有文件，按住 Shift 启动可跳过", "未保存草稿不会自动恢复"),
        new("资料目录", "打开或切换本地文件夹，保留已开的标签与修改", "Ctrl+Shift+O 或 文件 → 打开文件夹"),
        new("资料目录", "搜索文件名、节点、正文、关系和文本，优先读取已打开的内容", "Ctrl+Shift+F 聚焦搜索框，输入关键词按 Enter"),
        new("资料目录", "定位结果，返回目录", "单击结果或 ↓ 后按 Enter，在搜索框或列表按 Esc 清空"),
        new("资料目录", "区分同名连线", "同方向、同端点的同名关系按 1/2、2/2 编号。提示内容变化时重新搜索"),
        new("资料目录", "移动画布或上级目录", "图片引用路径同步更新。若索引更新失败，在新位置重新打开画布"),
        new("资料目录", "收起或显示左侧目录", "左侧「项目」或 Ctrl+B"),
        new("资料目录", "新建文本、画布或文件夹", "目录上方按钮或右键；Enter 创建，Esc 取消"),
            new("资料目录", "文本默认 .md，也可输入 .txt", "确认后立即创建并打开文件"),
            new("资料目录", "展开子目录，打开画布、TXT、MD 或 LOG", "双击或选中后按 Enter"),
        new("资料目录", "重命名、移动或复制磁盘版本", "右键文件或文件夹，目标限当前资料夹"),
        new("资料目录", "移入资料回收站前先关闭相关标签", "恢复时右键回收站内的项目，选择移动到…"),
        new("资料目录", "同一路径切回原标签，同名不同路径各自打开", "双击文件"),
        new("资料目录", "重新读取目录并收起子目录", "点击目录标题旁的刷新按钮"),

        new("新建与保存", "选择页面类型，预览项尚未完整实现", "新建窗口左侧列表"),
        new("新建与保存", "分别填写文件名和扩展名", "新建文本右侧输入框"),
        new("新建与保存", "创建页面或取消", "Enter 或 Esc"),
        new("新建与保存", "取消新建", "点击新建窗口外部"),
        new("新建与保存", "新建测试预览页", "Shift+双击标签栏空白处"),
        new("新建与保存", "查看保存状态和目标路径", "底栏悬停文件名或保存状态"),
        new("新建与保存", "关闭标签或退出时逐页确认未保存的修改", "保存、放弃更改并关闭或取消"),
        new("新建与保存", "画布首次保存选择位置，新建文本保存到默认目录", "Ctrl+S"),
        new("新建与保存", "保存画布副本并切换到副本", "文件 → 画布另存为"),

        new("保存冲突", "其他程序改写或移走了文件", "先取消可保留编辑。打开外部版本对照前，建议另存副本"),
        new("保存冲突", "另存副本，保留当前标签", "选择新文件名。原标签路径和未保存状态不变，关闭或退出也会暂停"),
        new("保存冲突", "强制覆盖或重新创建", "再次确认后才写入。外部修改将丢失，期间再次变化会重新提示"),
        new("保存冲突", "只读、占用或原目录不可用", "解除占用或恢复目录后重试。不要删除原文件"),
        new("保存冲突", "备份含图片的作品", "画布保存图片引用。请同时备份画布、文本和完整资源库"),

        new("标签切换", "关闭当前标签", "Ctrl+W"),
        new("标签切换", "循环切换到下一个标签", "Ctrl+Tab"),
        new("标签切换", "循环切换到上一个标签", "Ctrl+Shift+Tab"),
        new("标签切换", "选中标签", "左击标签"),
        new("标签切换", "关闭指定标签", "中键单击或点击 ×"),
        new("标签切换", "关闭后优先选中右侧标签，没有时选左侧", "关闭当前标签"),
        new("标签切换", "关闭所有标签后，工作区留空", "Ctrl+N 新建或 Ctrl+O 打开"),
        new("标签切换", "浏览未显示的标签行", "在标签栏滚动滚轮"),
        new("标签切换", "切换相邻标签，到边界停止", "标签栏内 Ctrl+滚轮"),

        new("标签管理", "切换单行与多行显示", "Ctrl+Shift+M"),
        new("标签管理", "新建标签", "双击标签栏空白处"),
        new("标签管理", "打开新建和布局菜单", "右击标签栏空白处"),
        new("标签管理", "固定到前方或取消固定", "点击标签上的图钉"),
        new("标签管理", "在固定区或普通区内排序", "拖动标签"),
        new("标签管理", "拖动时滚动标签行", "拖至标签栏上沿或下沿"),
        new("标签管理", "查看标签信息和文件路径", "悬停在标签上"),
        new("标签管理", "复制文件路径（有路径时可用）", "悬停标签 → Copy Path"),

        new("画布元素", "查看概念详情", "单击概念框。拖动时默认保留右栏，可在设置 → 工作区开启跟随"),
        new("添加元素", "进入或退出添加状态", "单击左上角的元素图标"),
        new("添加元素", "展开或收起添加选项", "单击图标右侧的箭头"),
        new("添加元素", "更换元素类型，保留选中状态", "点击概念、图片或表格"),
        new("添加元素", "默认放置一次", "选中工具后单击空白处"),
        new("添加元素", "切换单次或连续放置", "单击展开区域最右侧的单次或连续按钮"),
        new("添加元素", "退出放置", "单击主按钮、Esc 或右键"),
        new("文本编辑", "分离为独立窗口", "将文本标签拖出标签栏，画布和主页留在主窗口"),
        new("文本编辑", "移回主窗口", "拖动独立窗口标题栏至主标签栏，或点击「停靠」"),
        new("资源管理器", "在左栏打开或召回资源", "点击左侧「资源」，再次点击收起"),
        new("资源管理器", "移动至左栏、右栏、主标签或浮窗", "拖动资源标题或标签，也可点侧栏的 ⋯"),
        new("资源管理器", "停靠或分离", "拖到主标签栏或窗口左右边缘停靠，拖到中央分离，Esc 取消"),
        new("资源管理器", "主页与快速访问", "拖动固定目录排序，右键取消固定。从主页地址栏箭头进入待整理、回收站或历史版本"),
        new("资源管理器", "整理项目原图", "项目导入默认暂存原图。打开待整理，剪切原图并粘贴到全局目录。待整理不接受手动移入"),
        new("资源管理器", "浏览目录", "双击进入，Alt+← / → 前后导航，Alt+↑ 上一级，Alt+D 输入路径。点路径中的省略号展开上级目录"),
        new("资源管理器", "导入文件", "选择文件或文件夹后自动开始，也可从系统拖入或复制后按 Ctrl+V。高级导入可混选来源，临时指定位置、类型和冲突策略"),
        new("资源管理器", "导入历史", "在「导入 → 导入历史」双击批次，筛选结果、定位或重试。取消保留完成项，Ctrl+Z 可撤销当前资源页最近一批变更"),
        new("资源管理器", "批量导入", "默认合并同名目录。在浏览与分类设置中可改为提醒、静默重命名或跳过。文件冲突单独处理"),
        new("资源管理器", "删除全局图片", "选中全局原图按 Delete，核对已知引用后移入回收站。从导航窗格的「回收站」恢复原图并重连。项目中移除引用只影响该位置"),
        new("资源管理器", "通知", "点击顶栏铃铛查看导入批次和任务异常。提醒显示一分钟，悬停暂停计时。关闭卡片后仍可在面板中查看"),
        new("资源管理器", "维护任务", "在「设置 → 资源管理器 → 定时任务与执行历史」中调整周期、立即执行或取消。关闭应用后不运行，重新打开时补跑到期任务"),
        new("资源管理器", "整理暂存批次", "在「待整理 → … → 整理暂存批次」中立即整理。自动批次按导入时间归组，默认达到 50 个批次时提前按日合并。手动移出的图片不参与"),
        new("资源管理器", "修复图片文件", "回收站中点「检查文件与索引」，选择缺失或损坏的记录，再点「修复文件」。可从磁盘指定原图，核验一致后方可修复"),
        new("资源管理器", "到期清理", "回收站到期清理默认关闭。启用后至少提前 24 小时预告，点击铃铛查看并恢复。删除通知不会取消清理，停用任务可撤销预告"),
        new("资源管理器", "恢复图片", "在「历史版本」中恢复旧版或另存为独立图片。「检查文件与索引」列出异常，不会自动删除文件"),
        new("资源管理器", "合并重复图片", "在「… → 重复资源」中选一组，点「选择保留项…」。确认后其余副本进入回收站，旧画布转向保留项。当前不能一键撤销"),
        new("资源管理器", "恢复忽略记录", "在「… → 已忽略记录」中查看来源批次或多选恢复。忽略默认保留 180 天，到期后可手动重新扫描"),
        new("资源管理器", "检查重复图片", "在「导入」中扫描当前位置或全局库，再点「重复资源」按批次查看"),
        new("资源管理器", "未保存的属性", "星号表示有草稿。切换目录可保留，退出应用前请点「保存属性」"),
        new("资源管理器", "新建文档", "在普通目录点「新建」，选择 Markdown 或纯文本，输入名称后按 Enter。项目目录引用全局同路径的原件"),
        new("资源管理器", "删除子库", "选中子库按 Delete。确认后全局文件进入回收站，项目子库只移除引用与附加信息"),
        new("资源管理器", "添加标签与备注", "选图后点「详情」，用 / 分层、逗号分隔，点「保存属性」"),
        new("资源管理器", "组合筛选", "点「标签」勾选条件，清除路径保留筛选；右键目录可固定到快捷访问"),
        new("资源管理器", "跨项目复制或剪切引用", "切换项目后按 Ctrl+V，引用带上别名、标签和备注。全局库与项目库之间只能复制"),
        new("资源管理器", "新建子库、重命名", "Ctrl+Shift+N 新建子库，F2 重命名，Ctrl+C / X / V 复制、剪切或粘贴"),
        new("资源管理器", "独立预览", "双击图片或 Enter，← / → 切换同目录图片，Esc 关闭"),
        new("资源管理器", "跨库拖放", "全局拖入项目建立引用，项目图片拖回全局定位原图。拖到画布标签可切换画布"),
        new("资源管理器", "选择与插入", "单击选中，右键选择画布或直接拖图。整表在画布按 Ctrl+V 粘贴"),
        new("资源管理器", "多选与缩放", "Ctrl 点选、Shift 连选或拖动空白区域框选。Ctrl+滚轮缩放缩略图"),
        new("画布图片", "导入 PNG、JPEG 或 BMP", "从文件资源管理器拖入画布，同批可一次撤销"),
        new("画布图片", "等比调整当前图片大小", "拖动右下角手柄，或图片上 Ctrl+滚轮"),
        new("画布视角", "以指针为中心缩放", "滚轮"),
        new("画布视角", "独立放大预览，Esc 关闭预览", "双击画布图片"),
        new("画布视角", "以画布中心缩放，点击百分比恢复 100%", "底栏 − / +"),
        new("画布视角", "将元素居中显示，最低缩放 25%", "显示 → 显示全部元素"),
        new("画布视角", "平移画布", "未选工具时左键拖动空白处，或中键拖动"),

        new("概念节点", "新建概念节点", "选中概念工具后单击画布"),
        new("画布元素", "选中或移动元素", "单击或拖动元素。起始阈值和空白平移时的选择行为可在设置 → 工作区调整"),
        new("画布元素", "取消移动、调整尺寸或平移", "松开鼠标前按 Esc，恢复到本次拖动开始时"),
        new("画布元素", "查看撤销、重做记录与容量", "顶栏时钟按钮打开操作历史，拖动标题移动面板。设置 → 工作区调整每个栈的容量"),
        new("画布元素", "保存画布", "Ctrl+S。拖动、框选、连线或调整尺寸时先松开鼠标或按 Esc"),
        new("画布表格", "提交当前单元格", "切格、退出编辑或保存时提交一次。编辑时可在单元格内撤销"),
        new("画布元素", "撤销或重做当前画布操作", "Ctrl+Z 或 Ctrl+Y。默认确认后撤销整组正文。设置 → 工作区可开启逐步撤销。保存后保留重做"),
        new("添加元素", "放置即创建概念", "Esc 放弃标题输入并保留节点，再按 Esc 退出连续放置"),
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
        new("画布元素", "表格低于 50% 时只能移动", "放大后可连线和删除"),
        new("画布元素", "保存后写入 v2，旧版程序无法打开", "旧文件需保留时先另存为"),
        new("概念节点", "编辑标题", "双击节点"),
        new("概念节点", "确认或取消编辑", "Enter 或 Esc"),
        new("概念节点", "框选元素中心和关系标签中心", "Shift + 左键拖动空白处"),
        new("概念节点", "删除高亮对象及元素关联线", "画布获得焦点后按 Delete / 退格"),
        new("节点正文", "开始新一组正文编辑", "单击画布空白处、按 Esc 返回画布、选择其他元素或切换标签。平移画布保留当前分组"),
        new("节点正文", "逐步撤销或重做正文", "Ctrl+Z 或 Ctrl+Y。仅当对应历史栈最上方是本节点的正文时可用。撤到本组开头后，可回到画布继续撤销"),
        new("关系连线", "切换标签时保留输入", "默认开启，设置 → 工作区可关闭。Esc 放弃本次输入"),
        new("概念节点", "取消选择", "单击空白处或 Esc"),

        new("关系连线", "连接同一画布中的两个元素", "Shift + 左键拖动"),
        new("关系连线", "选预设或输入关系，确认或取消", "Enter 或 Esc"),
        new("关系连线", "选中关系", "单击连线或标签"),
        new("关系连线", "编辑关系", "双击连线"),
        new("关系连线", "删除关系，保留两端元素", "选中连线后按 Delete"),

        new("节点正文", "查看设定，取消选择后保留正文", "单击一个节点"),
        new("节点正文", "切换 Markdown 阅读与编辑，阅读时 Esc 返回编辑", "Ctrl+E 或点击右栏阅读 / 编辑"),
        new("节点正文", "调整左右栏宽度", "拖动分隔线，双击恢复默认宽度"),
        new("节点正文", "收起或展开正文栏", "右栏 × 关闭，显示菜单重新打开。自动切换见设置 → 工作区"),
        new("节点正文", "结束正文编辑，焦点回到画布", "Esc"),

        new("文本编辑", "切换 .md 阅读与编辑，Esc 返回源码", "Ctrl+E 或点击底部阅读 / 编辑"),
        new("文本编辑", "跳转到指定行，自动折行不计入行号", "Ctrl+G 或点击底部行号"),
        new("文本编辑", "确认跳转或取消", "Enter 或 Esc"),
        new("文本编辑", "向上或向下翻页", "PgUp / PgDn"),
        new("文本编辑", "选中全文", "Ctrl+A"),
        new("文本编辑", "撤销或重做", "Ctrl+Z 或 Ctrl+Y"),
        new("文本编辑", "逐级调整字号（10 至 40）", "正文内 Ctrl+滚轮"),
        new("文本编辑", "选择字号或恢复默认字号 16", "顶栏显示 → 字号"),

        new("设置与窗口", "调整多行上限、标签宽高和间距", "顶栏齿轮 → 标签栏设置"),
        new("设置与窗口", "取消说明面板并返回工作区", "点击面板外部"),
        new("设置与窗口", "关闭设置或操作说明", "Esc"),
        new("设置与窗口", "移动窗口或切换最大化", "拖动或双击顶栏空白处"),
        new("设置与窗口", "调整文本左右和上下留白", "设置 → 文本布局"),
        new("设置与窗口", "切换操作分类", "点击左侧分类"),
        new("设置与窗口", "跨分类查找操作或快捷键", "顶部搜索框"),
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

        // Prefer exact shortcuts, so Ctrl+S does not bring up Ctrl+Shift+Tab.
        bool MatchesKey(Entry entry) => entry.Gesture.Split(" 或 ").Any(key => Normalize(key) == query);
        bool exact = query.Contains('+') && Actions.Any(MatchesKey);
        var results = new List<Entry>();
        string previous = "";
        foreach (var entry in Actions)
        {
            var searchable = Normalize(entry.Group + entry.Action + entry.Gesture);
            if (exact ? !MatchesKey(entry) : !searchable.Contains(query)) continue;
            results.Add(entry with { Heading = previous == entry.Group ? "" : entry.Group });
            previous = entry.Group;
        }
        ShowEntries("搜索结果", results);
        ListScroll.ScrollToTop();
    }
}
