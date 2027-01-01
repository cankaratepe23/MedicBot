namespace MedicBot.Exceptions;

public class FileTooLargeException(long limitInBytes) : Exception($"The file is too large. The limit is {limitInBytes / 1024 / 1024} MB.");
