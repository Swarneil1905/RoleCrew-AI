namespace RoleCrew.Domain;

public sealed class LibraryConflictException() : InvalidOperationException("The file already exists or has changed. Reopen the saved file or choose a new name.");
