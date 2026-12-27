namespace MiniMonitorUtils;

internal static class AppLog
{
  public static readonly string Folder = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniMonitorUtils", "logs");

  public static void Write(string message)
  {
    try
    {
      Directory.CreateDirectory(Folder);
      var file = new FileInfo(Path.Combine(Folder, "app.log"));
      if (file.Exists && file.Length >= 1024 * 1024)
        File.Move(file.FullName, file.FullName + ".1", overwrite: true);
      File.AppendAllText(file.FullName, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {message}\n");
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
    {
      // A locked log must not interrupt wake detection.
    }
  }
}
