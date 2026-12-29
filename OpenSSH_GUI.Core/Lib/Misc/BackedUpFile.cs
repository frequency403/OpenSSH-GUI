namespace OpenSSH_GUI.Core.Lib.Misc;

public record BackedUpFile
{
    public required FileInfo InitialFile { get; init; }
    public required FileInfo BackupFile { get; init; }

    public void Backup() { InitialFile.CopyTo(BackupFile.FullName, true); }

    public void Restore() { BackupFile.MoveTo(InitialFile.FullName, true); }

    public void Delete() { BackupFile.Delete(); }

    public override string ToString() => $"{InitialFile.FullName} -> {BackupFile.FullName}";
}