using PermissionMaze.Engine;

namespace PermissionMaze.Models;

public sealed record AccessCheckRequest(string User, string Path, AccessKind Access);

public sealed record ActiveUserRequest(string User);

public sealed record CreateNodeRequest(string Parent, string Name, string Type, string? Owner, string? Group, string? Mode, bool Sensitive, string? Content);

public sealed record ChmodRequest(string Path, string Mode);

public sealed record ChownRequest(string Path, string? Owner, string? Group, bool Recursive);

public sealed record SensitiveRequest(string Path, bool Sensitive);

public sealed record CreateUserRequest(string Name, string? FullName, int? Uid, IReadOnlyList<string>? Groups, bool CreateHome);

public sealed record UserGroupsRequest(IReadOnlyList<string> Groups);

public sealed record CreateGroupRequest(string Name, int? Gid, IReadOnlyList<string>? Members);

public sealed record TerminalRequest(string Command);

public sealed record FixRequest(string Id);

public sealed record ScenarioMetaRequest(string Name, string? Description);

public sealed record ApiError(string Error, string? Code = null);
