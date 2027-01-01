using System.IO;
using System.Text.Json;

namespace ConceptCanvas.ResourceManagement;

internal sealed partial class ResourceManager
{
    internal Task<string> RepairAsync(ResourceStore.RepairTarget repair, string source) => Task.Run(() =>
    {
        string notice;
        lock (_importGate) notice = Store.Repair(repair, source);
        if (repair.Backup == null)
        {
            InvalidateImage(repair.Image.Id);
            ImagesChanged?.Invoke();
        }
        return notice;
    });
}

internal sealed partial class ResourceStore
{
    internal record RepairTarget(ImageResource Image, string? Backup, string Batch,
        string? ObservedHash, IReadOnlyList<string> Sources);

    internal string Repair(RepairTarget repair, string source)
    {
        var image = repair.Image;
        string id = image.Id.ToString("N");
        string target = repair.Backup == null ? LibraryRoot.ImageFile(root, image.RelativePath)
            : LibraryRoot.BackupFile(root, repair.Backup);
        source = Path.GetFullPath(source);
        if (string.Equals(source, target, StringComparison.OrdinalIgnoreCase))
            throw new IOException("请选择另一份完整图片。");
        LibraryRoot.RejectLink(source);
        for (var parent = Directory.GetParent(source); parent != null; parent = parent.Parent)
            LibraryRoot.RejectLink(parent.FullName);
        using var input = File.OpenRead(source);
        if (input.Length is <= 0 or > 32 * 1024 * 1024) throw new IOException("候选文件大小异常。");
        var candidate = ResourceManager.Inspect(input, image.Id, image.Name);
        if (candidate.Checksum != image.Checksum || candidate.Width != image.Width || candidate.Height != image.Height)
            throw new IOException("所选文件与原始记录不符，未修改文件。");

        using var db = Open();
        db.Run("BEGIN IMMEDIATE");
        if (repair.Backup == null)
        {
            if (ActiveImage(db, image.Id) != image ||
                db.Run("SELECT 1 FROM Resources WHERE Kind='Image' AND Path=? COLLATE NOCASE AND Id<>?", image.RelativePath, id) != null)
                throw new IOException("图片索引已变化或存在路径冲突，请重新检查。");
        }
        else
        {
            var data = db.Run("SELECT Original FROM OldImages WHERE Backup=? AND Batch=?", repair.Backup, repair.Batch);
            if (data == null || JsonSerializer.Deserialize<ImageResource>(data) != image)
                throw new IOException("回收站记录已变化，请重新检查。");
        }
        string? actual = File.Exists(target) ? FileDigest(target) : null;
        if (actual != repair.ObservedHash || actual == image.Checksum)
            throw new IOException("目标文件已变化，请重新检查。");

        // A moved managed image can be reconnected without copying or moving its bytes.
        string relative = LibraryRoot.RelativeFile(root, source);
        if (repair.Backup == null && actual == null && relative.StartsWith("images" + Path.DirectorySeparatorChar,
            StringComparison.Ordinal) && ResourceManager.MatchesImageName(candidate, relative) &&
            db.Run("SELECT 1 FROM Resources WHERE Kind='Image' AND Path=? COLLATE NOCASE", relative) == null)
        {
            LibraryRoot.ImageFile(root, relative);
            db.Run("UPDATE Resources SET Path=? WHERE Id=?", relative, id);
            db.Run("COMMIT");
            return "已重新关联库内原图，文件位置保持不变。";
        }

        if (repair.Backup == null && !ResourceManager.MatchesImageName(candidate, image.RelativePath))
            throw new IOException("原路径中的资源标识无效，不能直接补写。");

        // No index change in this branch. Hold the write reservation through file publication.
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        Directory.CreateDirectory(LibraryRoot.Managed(root, "images"));
        using var staged = StagedImage.Write(root, input);
        if (actual == null)
        {
            staged.Publish(target);
            staged.Commit();
            return "已补回缺失文件，来源文件保留。";
        }
        string folder = Path.Combine(LibraryRoot.Metadata(root), "RepairBackups");
        LibraryRoot.RejectLink(folder);
        Directory.CreateDirectory(folder);
        LibraryRoot.RejectLink(folder);
        string preserved = Path.Combine(folder, $"{id}-{Guid.NewGuid():N}.bak");
        VerifyBytes(target, actual);
        staged.Replace(target, preserved);
        return "已修复，修复前的文件保存在 " + preserved;
    }
}
