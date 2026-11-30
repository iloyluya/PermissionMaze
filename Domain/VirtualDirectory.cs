namespace PermissionMaze.Domain;

public sealed class VirtualDirectory : VirtualNode
{
    private readonly SortedDictionary<string, VirtualNode> _children = new(StringComparer.Ordinal);

    public VirtualDirectory(long inode, string name, int uid, int gid, int mode)
        : base(inode, name, uid, gid, mode)
    {
    }

    public override bool IsDirectory => true;
    public override long Size => 4096;
    public IReadOnlyCollection<VirtualNode> Children => _children.Values;

    /// <summary>ls -l bağlantı sayısı: kendisi, üstündeki girdi ve her alt dizindeki "..".</summary>
    public int LinkCount => 2 + _children.Values.Count(c => c.IsDirectory);

    public VirtualNode? Find(string name) => _children.GetValueOrDefault(name);

    internal void Add(VirtualNode node)
    {
        _children.Add(node.Name, node);
        node.Parent = this;
    }

    internal void Remove(VirtualNode node)
    {
        _children.Remove(node.Name);
        node.Parent = null;
    }
}
