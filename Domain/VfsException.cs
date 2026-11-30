namespace PermissionMaze.Domain;

/// <summary>Linux errno değerlerinin sanal dosya sisteminde kullanılan alt kümesi.</summary>
public enum VfsError
{
    NotFound,        // ENOENT
    AccessDenied,    // EACCES
    NotPermitted,    // EPERM
    AlreadyExists,   // EEXIST
    NotADirectory,   // ENOTDIR
    IsADirectory,    // EISDIR
    NotEmpty,        // ENOTEMPTY
    InvalidArgument  // EINVAL
}

public sealed class VfsException : Exception
{
    public VfsException(VfsError code, string message) : base(message)
    {
        Code = code;
    }

    public VfsError Code { get; }

    /// <summary>coreutils'in Türkçe yerelleştirmesindeki errno metinleri.</summary>
    public static string Describe(VfsError code) => code switch
    {
        VfsError.NotFound => "Böyle bir dosya ya da dizin yok",
        VfsError.AccessDenied => "Erişim engellendi",
        VfsError.NotPermitted => "İşleme izin verilmedi",
        VfsError.AlreadyExists => "Dosya zaten var",
        VfsError.NotADirectory => "Bir dizin değil",
        VfsError.IsADirectory => "Bir dizin",
        VfsError.NotEmpty => "Dizin boş değil",
        _ => "Geçersiz argüman"
    };
}
