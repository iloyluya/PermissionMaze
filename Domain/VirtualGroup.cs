namespace PermissionMaze.Domain;

/// <summary>/etc/group satırının modeli. Members yalnızca ek (supplementary) üyeleri içerir.</summary>
public sealed class VirtualGroup
{
    public VirtualGroup(string name, int gid)
    {
        Name = name;
        Gid = gid;
    }

    public string Name { get; }
    public int Gid { get; }
    public SortedSet<string> Members { get; } = new(StringComparer.Ordinal);
}
