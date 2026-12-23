using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
namespace ULTRAKILL.Bloodlink.Replays
{
    // Encodes one queued snapshot into the raw (uncompressed) payload and
    // returns whether that payload is a keyframe. Runs on the disk worker.
    internal delegate bool ReplayChunkEncoder(object snapshot, BinaryWriter output);

    internal sealed class ReplayFrameWriter : IDisposable
    {
        internal const int DefaultQueueCapacity = 64;
        private sealed class Chunk { internal float Time; internal object Snapshot; internal Func<object,string> Serialize; internal ReplayChunkEncoder Encode; internal bool Full; }
        private readonly BlockingCollection<Chunk> queue;
        private readonly Thread thread;
        private readonly BinaryWriter writer;
        private volatile Exception failure;
        private bool closed;
        private volatile bool finished;
        internal bool IsFinished => finished;
        internal Exception Error => failure;
        internal int QueuedFrames => queue.Count;
        internal long WrittenFrames => Interlocked.Read(ref writtenFrames);
        internal long WrittenBytes => Interlocked.Read(ref writtenBytes);
        private long writtenFrames, writtenBytes;
        private readonly bool includeKeyframes;
        private readonly string completionPath;
        private readonly string metadataPath;
        private readonly object metadataGate = new object();
        private object metadataSnapshot;
        private Func<object, string> metadataSerialize;
        private int metadataVersion, writtenMetadataVersion;
        private sealed class Asset { internal string Name; internal object Snapshot; internal Func<object,string> Serialize; internal long Bytes; }
        private readonly ConcurrentQueue<Asset> assets = new ConcurrentQueue<Asset>();
        private readonly string meshDirectory;
        private long pendingAssetBytes;
        private int pendingAssetCount;
        // Reused by the worker for every frame: no per-frame payload strings,
        // byte[] copies or compressed ToArray() snapshots reach the GC.
        private readonly MemoryStream raw = new MemoryStream(64 * 1024);
        private readonly MemoryStream compressed = new MemoryStream(32 * 1024);
        private readonly BinaryWriter rawWriter;
        private readonly StreamWriter rawText;
        internal ReplayFrameWriter(string path, bool includeKeyframes = false, int queueCapacity = DefaultQueueCapacity)
        {
            this.includeKeyframes=includeKeyframes;
            queue = new BlockingCollection<Chunk>(Math.Max(1, queueCapacity));
            completionPath=path+".ready";
            metadataPath=Path.Combine(Path.GetDirectoryName(path),"info.json");
            meshDirectory=Path.Combine(Path.GetDirectoryName(path),"meshes");
            rawWriter = new BinaryWriter(raw, new UTF8Encoding(false), true);
            rawText = new StreamWriter(raw, new UTF8Encoding(false), 16 * 1024, true);
            writer = new BinaryWriter(new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.Read, 64 * 1024));
            thread = new Thread(WriteLoop) { IsBackground=true, Name="Bloodlink replay disk writer", Priority=ThreadPriority.BelowNormal }; thread.Start();
        }
        internal bool TryWrite(float time,object snapshot,Func<object,string> serialize,bool full = true)
        {
            if(failure!=null)throw new IOException("Replay disk writer failed.",failure);
            if(closed)return false;
            return queue.TryAdd(new Chunk { Time=time,Snapshot=snapshot,Serialize=serialize,Full=full });
        }
        // Binary path: the encoder owns keyframe policy and runs on the worker.
        internal bool TryWrite(float time, object snapshot, ReplayChunkEncoder encode)
        {
            if (encode == null) throw new ArgumentNullException(nameof(encode));
            if (failure != null) throw new IOException("Replay disk writer failed.", failure);
            if (closed) return false;
            return queue.TryAdd(new Chunk { Time = time, Snapshot = snapshot, Encode = encode });
        }
        // The caller supplies an immutable DTO snapshot. Only the disk worker
        // serializes/writes it, and rapid updates coalesce into one latest value.
        internal void SetMetadata(object snapshot, Func<object,string> serialize)
        {
            if(failure!=null)throw new IOException("Replay disk writer failed.",failure);
            if(closed)throw new ObjectDisposedException(nameof(ReplayFrameWriter));
            lock(metadataGate){metadataSnapshot=snapshot;metadataSerialize=serialize;metadataVersion++;}
        }
        // Lets the capture skip reading mesh arrays it could not queue anyway.
        internal bool MeshQueueFull => Interlocked.Read(ref pendingAssetBytes) >= 64L * 1024 * 1024 || Volatile.Read(ref pendingAssetCount) >= 128;
        internal bool TryWriteMesh(string name, object snapshot, Func<object,string> serialize, long estimatedBytes)
        {
            if (name == null || Path.GetFileName(name) != name || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || !name.EndsWith(".json", StringComparison.Ordinal) || name.Contains(".."))
                throw new ArgumentException("Mesh assets require a local JSON filename.", nameof(name));
            if (failure != null) throw new IOException("Replay disk writer failed.", failure);
            if (closed || estimatedBytes < 0 || estimatedBytes > 64L * 1024 * 1024) return false;
            long bytes = Interlocked.Add(ref pendingAssetBytes, estimatedBytes);
            int count = Interlocked.Increment(ref pendingAssetCount);
            if (bytes > 64L * 1024 * 1024 || count > 128)
            { Interlocked.Add(ref pendingAssetBytes, -estimatedBytes); Interlocked.Decrement(ref pendingAssetCount); return false; }
            assets.Enqueue(new Asset { Name = name, Snapshot = snapshot, Serialize = serialize, Bytes = estimatedBytes });
            return true;
        }
        private void WriteMeshes(int budget)
        {
            for (int i = 0; i < budget && assets.TryDequeue(out var asset); i++)
            {
                try
                {
                    Directory.CreateDirectory(meshDirectory);
                    File.WriteAllText(Path.Combine(meshDirectory, asset.Name), asset.Serialize(asset.Snapshot), new UTF8Encoding(false));
                }
                finally { Interlocked.Add(ref pendingAssetBytes, -asset.Bytes); Interlocked.Decrement(ref pendingAssetCount); }
            }
        }
        private void WriteMetadata()
        {
            object snapshot;Func<object,string> serialize;int version;
            lock(metadataGate)
            {
                version=metadataVersion;
                if(version==writtenMetadataVersion)return;
                snapshot=metadataSnapshot;serialize=metadataSerialize;
            }
            var temporary=metadataPath+".tmp";
            File.WriteAllText(temporary,serialize(snapshot),new UTF8Encoding(false));
            if(File.Exists(metadataPath))File.Replace(temporary,metadataPath,null);
            else File.Move(temporary,metadataPath);
            writtenMetadataVersion=version;
        }
        private void WriteChunk(Chunk chunk)
        {
            raw.SetLength(0);
            bool full;
            if (chunk.Encode != null) { full = chunk.Encode(chunk.Snapshot, rawWriter); rawWriter.Flush(); }
            else { full = chunk.Full; rawText.Write(chunk.Serialize(chunk.Snapshot)); rawText.Flush(); }
            if (raw.Length > ReplayFileReader.MaxFrameBytes) throw new InvalidDataException("A replay sample exceeds the size a player can open.");
            compressed.SetLength(0);
            using (var gzip = new GZipStream(compressed, CompressionLevel.Fastest, true))
                gzip.Write(raw.GetBuffer(), 0, (int)raw.Length);
            int size = (int)compressed.Length;
            writer.Write(chunk.Time); if (includeKeyframes) writer.Write(full); writer.Write(size);
            writer.Write(compressed.GetBuffer(), 0, size);
            Interlocked.Increment(ref writtenFrames); Interlocked.Add(ref writtenBytes, size + 9);
            // Keep the reusable buffers from pinning one exceptional keyframe.
            // Capacity below Length throws, which would end the recording here.
            if (raw.Capacity > 32 * 1024 * 1024) { raw.SetLength(0); raw.Capacity = 64 * 1024; }
            if (compressed.Capacity > 16 * 1024 * 1024) { compressed.SetLength(0); compressed.Capacity = 32 * 1024; }
        }
        private void WriteLoop()
        {
            try
            {
                int count=0;
                foreach(var chunk in queue.GetConsumingEnumerable())
                {
                    WriteChunk(chunk);
                    if(++count%20==0)writer.Flush();
                    WriteMetadata();
                    WriteMeshes(8);
                }
            }
            catch(Exception e){failure=e;}
            finally { try { writer.Dispose(); if(failure==null) { WriteMeshes(int.MaxValue); WriteMetadata(); File.WriteAllText(completionPath,"complete"); } } catch(Exception e) { failure=e; } finally { while (assets.TryDequeue(out _)) { } finished=true; } }
        }
        public void Dispose()
        {
            if(closed)return;closed=true;queue.CompleteAdding();
            // Finish asynchronously: stopping a recording must not stall the
            // Unity thread for disk compression. Only .ready files are browseable.

        }
    }
}
