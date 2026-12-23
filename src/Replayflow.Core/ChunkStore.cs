using System.Runtime.InteropServices;

namespace Replayflow.Core;

/// <summary>Where the rolling buffer keeps its pieces of video and sound.</summary>
public interface IChunkStore
{
    /// <summary>Opens a chunk for writing and creates it if needed. Skipped parts read back as zeros.</summary>
    /// <param name="capacity">Largest size the chunk will ever have.</param>
    Stream OpenWrite(string name, int capacity);

    /// <returns>Null if there is no such chunk.</returns>
    Stream? OpenRead(string name);

    /// <summary>Does nothing if there is no such chunk.</summary>
    void Delete(string name);
}

public sealed class FileStore(string folder) : IChunkStore
{
    public Stream OpenWrite(string name, int capacity) => new FileStream(PathOf(name), FileMode.OpenOrCreate, FileAccess.Write,
        FileShare.ReadWrite, bufferSize: 128 * 1024);

    public Stream? OpenRead(string name)
    {
        string path = PathOf(name);
        return File.Exists(path) ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite) : null;
    }

    public void Delete(string name) => File.Delete(PathOf(name));

    public string PathOf(string name) => Path.Combine(folder, name);
}

/// <summary>
/// Keeps the chunks in memory outside of the garbage collector, so that Windows gets the space back
/// immediately. Reading a deleted chunk throws, it never touches foreign memory.
/// </summary>
public sealed class MemoryStore : IChunkStore, IDisposable
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Block> _blocks = [];

    public Stream OpenWrite(string name, int capacity)
    {
        lock (_gate)
        {
            if (!_blocks.TryGetValue(name, out Block? block)) _blocks[name] = block = new Block(capacity);
            return new UnmanagedMemoryStream(block, 0, capacity, FileAccess.Write);
        }
    }

    public Stream? OpenRead(string name)
    {
        lock (_gate)
            return _blocks.TryGetValue(name, out Block? block)
                ? new UnmanagedMemoryStream(block, 0, (long)block.ByteLength, FileAccess.Read)
                : null;
    }

    public void Delete(string name)
    {
        lock (_gate)
            if (_blocks.Remove(name, out Block? block)) block.Dispose();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (Block block in _blocks.Values) block.Dispose();
            _blocks.Clear();
        }
    }

    private sealed unsafe class Block : SafeBuffer
    {
        public Block(int bytes) : base(ownsHandle: true)
        {
            SetHandle((nint)NativeMemory.AllocZeroed((nuint)bytes));
            Initialize((ulong)bytes);
        }

        protected override bool ReleaseHandle()
        {
            NativeMemory.Free((void*)handle);
            return true;
        }
    }
}
