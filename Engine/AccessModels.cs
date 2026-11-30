using PermissionMaze.Domain;

namespace PermissionMaze.Engine;

/// <summary>Bir sürecin bir yol üzerinde istediği işlem.</summary>
public enum AccessKind
{
    /// <summary>Dosya: içeriği okuma (r). Dizin: girdileri listeleme (r).</summary>
    Read,
    /// <summary>Dosya: içeriği değiştirme (w). Dizin: girdi ekleme/silme (w + x).</summary>
    Write,
    /// <summary>Dosya: çalıştırma (x). Dizin: içine girme / arama (x).</summary>
    Execute,
    /// <summary>Hedef dizinde yeni girdi oluşturma (dizinde w + x).</summary>
    Create,
    /// <summary>Hedefi silme ya da taşıma (üst dizinde w + x; hedefin kendi izinleri önemsizdir).</summary>
    Delete
}

public enum StepStatus
{
    Granted,
    Denied,
    NotReached
}

public enum StepRole
{
    /// <summary>Yol üzerinde geçilen dizin: yalnızca x (arama) gerekir.</summary>
    Traverse,
    /// <summary>Silme işleminde hedefin üst dizini: w + x gerekir.</summary>
    Parent,
    /// <summary>İşlemin asıl hedefi.</summary>
    Target
}

public sealed record AccessStep(
    string Path,
    string Name,
    bool IsDirectory,
    string Owner,
    string Group,
    string Mode,
    string Octal,
    StepRole Role,
    PermissionClass Class,
    string Triplet,
    string Required,
    string Missing,
    StepStatus Status,
    string Note);

public sealed record AccessResult(
    string User,
    string Path,
    AccessKind Access,
    string Operation,
    bool Allowed,
    bool Exists,
    string Summary,
    string? DeniedAt,
    string? Reason,
    IReadOnlyList<AccessStep> Steps);

/// <summary>Bir kullanıcının bir düğüm üzerindeki etkin hakları ve gerçekten ulaşıp ulaşamadığı.</summary>
public sealed record EffectiveAccess(
    string User,
    PermissionClass Class,
    string Triplet,
    bool Reachable,
    string? BlockedAt,
    bool CanRead,
    bool CanWrite,
    bool CanExecute,
    bool CanDelete,
    bool? CanCreate);

public sealed record AccessMapEntry(
    string Path,
    PermissionClass Class,
    string Triplet,
    bool Reachable,
    bool CanRead,
    bool CanWrite,
    bool CanExecute);
