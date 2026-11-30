using System.Text;

namespace PermissionMaze.Domain;

public sealed class VirtualFile : VirtualNode
{
    public VirtualFile(long inode, string name, int uid, int gid, int mode, string content, bool sensitive)
        : base(inode, name, uid, gid, mode)
    {
        Content = content;
        Sensitive = sensitive;
    }

    public string Content { get; set; }

    /// <summary>Senaryo yazarının "gizli veri" olarak işaretlediği dosya; analiz motoru buna göre ağırlık verir.</summary>
    public bool Sensitive { get; set; }

    public override bool IsDirectory => false;
    public override long Size => Encoding.UTF8.GetByteCount(Content);
}
