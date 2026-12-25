namespace KLaniBot;

// Use case: a transport or pairing regression has started a real server process and asks how many directories it
// watches. A server must watch none: a watch on its working directory covers the whole disk when a login service
// starts it in "/", and exhausted the memory of a computer that way.
public static class DirectoryWatches
{
    private const string WatchLinePrefix = "inotify ";

    // Linux only: the kernel lists every watch of a process under /proc.
    public static int Count(int processId)
    {
        string[] descriptors = Directory.GetFiles($"/proc/{processId}/fdinfo");
        return descriptors.Sum(CountInDescriptor);
    }

    private static int CountInDescriptor(string descriptor)
    {
        try
        {
            return File.ReadLines(descriptor).Count(line => line.StartsWith(WatchLinePrefix, StringComparison.Ordinal));
        }
        catch (IOException)
        {
            // The process closed this descriptor after it was listed.
            return 0;
        }
    }
}
