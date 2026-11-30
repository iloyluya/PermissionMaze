namespace PermissionMaze.Domain;

/// <summary>/etc/passwd satırının modeli. Birincil grup gid ile tutulur.</summary>
public sealed class VirtualUser
{
    public VirtualUser(string name, int uid, int gid, string home, string fullName)
    {
        Name = name;
        Uid = uid;
        Gid = gid;
        Home = home;
        FullName = fullName;
    }

    public string Name { get; }
    public int Uid { get; }
    public int Gid { get; set; }
    public string Home { get; set; }
    public string FullName { get; set; }
    public bool IsRoot => Uid == 0;
}
