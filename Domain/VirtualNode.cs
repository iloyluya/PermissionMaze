using System.Text;

namespace PermissionMaze.Domain;

/// <summary>Bir inode: sahiplik uid/gid sayılarıyla tutulur, adlar yalnızca gösterimde çözülür.</summary>
public abstract class VirtualNode
{
    private int _mode;

    protected VirtualNode(long inode, string name, int uid, int gid, int mode)
    {
        Inode = inode;
        Name = name;
        Uid = uid;
        Gid = gid;
        Mode = mode;
        Modified = DateTime.Now;
    }

    public long Inode { get; }
    public string Name { get; }
    public int Uid { get; set; }
    public int Gid { get; set; }
    public int Mode { get => _mode; set => _mode = value & PermissionBits.Mask; }
    public DateTime Modified { get; set; }
    public VirtualDirectory? Parent { get; internal set; }

    public abstract bool IsDirectory { get; }
    public abstract long Size { get; }

    public string Path
    {
        get
        {
            if (Parent is null) return "/";
            var parts = new Stack<string>();
            for (var n = this; n.Parent is not null; n = n.Parent) parts.Push(n.Name);
            var sb = new StringBuilder();
            foreach (var part in parts) sb.Append('/').Append(part);
            return sb.ToString();
        }
    }

    public int Depth
    {
        get
        {
            var depth = 0;
            for (var n = Parent; n is not null; n = n.Parent) depth++;
            return depth;
        }
    }

    /// <summary>Kökten başlayarak doğrudan üst dizine kadar olan dizinler (yol çözümleme sırası).</summary>
    public IReadOnlyList<VirtualDirectory> Ancestors()
    {
        var list = new List<VirtualDirectory>();
        for (var n = Parent; n is not null; n = n.Parent) list.Add(n);
        list.Reverse();
        return list;
    }
}
