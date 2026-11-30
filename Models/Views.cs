using System.Globalization;
using PermissionMaze.Domain;
using PermissionMaze.Engine;
using PermissionMaze.Services;

namespace PermissionMaze.Models;

public sealed record NodeView(
    long Inode,
    string Path,
    string Name,
    string? ParentPath,
    string Type,
    string Owner,
    string Group,
    int Uid,
    int Gid,
    string Octal,
    string Mode,
    long Size,
    bool Sensitive,
    int Depth,
    string Modified,
    int ChildCount);

public sealed record UserView(string Name, int Uid, int Gid, string PrimaryGroup, string Home, string FullName, IReadOnlyList<string> Groups);

public sealed record GroupView(string Name, int Gid, IReadOnlyList<string> Members, IReadOnlyList<string> PrimaryFor);

public sealed record StateView(
    long Revision,
    string ScenarioName,
    string? ScenarioDescription,
    string ActiveUser,
    string Cwd,
    string Prompt,
    string? ActiveChallengeId,
    IReadOnlyList<UserView> Users,
    IReadOnlyList<GroupView> Groups,
    IReadOnlyList<NodeView> Nodes,
    IReadOnlyList<ScenarioExpectation> Expectations,
    AnalysisReport Analysis,
    ChallengeCheck? Challenge);

public static class ViewMapper
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static NodeView Node(VirtualFileSystem fs, VirtualNode n) => new(
        n.Inode,
        n.Path,
        n.Parent is null ? "/" : n.Name,
        n.Parent?.Path,
        n.IsDirectory ? "directory" : "file",
        fs.UserName(n.Uid),
        fs.GroupName(n.Gid),
        n.Uid,
        n.Gid,
        PermissionBits.ToOctal(n.Mode),
        PermissionBits.ToLsString(n.Mode, n.IsDirectory),
        n.Size,
        n is VirtualFile f && SecurityAnalyzer.IsSensitive(f),
        n.Depth,
        n.Modified.ToString("dd MMM yyyy HH:mm", Turkish),
        (n as VirtualDirectory)?.Children.Count ?? 0);

    public static UserView User(VirtualFileSystem fs, VirtualUser u) => new(
        u.Name, u.Uid, u.Gid, fs.GroupName(u.Gid), u.Home, u.FullName, fs.GroupsOf(u).Select(g => g.Name).ToList());

    public static GroupView Group(VirtualFileSystem fs, VirtualGroup g) => new(
        g.Name, g.Gid, g.Members.ToList(), fs.Users.Where(u => u.Gid == g.Gid).Select(u => u.Name).ToList());

    public static StateView State(FileSystemStore store, AnalysisReport analysis, ChallengeCheck? challenge)
    {
        var fs = store.Fs;
        return new StateView(
            store.Revision,
            store.ScenarioName,
            store.ScenarioDescription,
            store.Session.User,
            store.Session.Cwd,
            TerminalCommandService.Prompt(store.Session),
            store.ActiveChallengeId,
            fs.Users.Select(u => User(fs, u)).ToList(),
            fs.Groups.Select(g => Group(fs, g)).ToList(),
            fs.Walk().Select(n => Node(fs, n)).ToList(),
            store.Expectations.ToList(),
            analysis,
            challenge);
    }
}
