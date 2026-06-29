namespace ConceptCanvas.Domain.Pages.Models
{
    public class PageState
    {
        public string Path { get; set; } = string.Empty; // 页面所在路径
        public DateTime CreatedTime { get; set; } = DateTime.Now; // 创建时间
        public DateTime? LastModifiedTime { get; set; } = null; // 最后编辑时间
        public DateTime? LastAccessTime { get; set; } = null; // 最后访问时间
        public string AppNotes { get; set; } = string.Empty; // 应用备注
        public string UserRemark { get; set; } = string.Empty; // 用户备注
        public bool IsSaved { get; set; } = false; // 是否已保存
        public int ActivityLevel { get; set; } = 0; // 活跃度
        public int VisitCount { get; set; } = 0; // 访问频率
    }
}