using System.IO.Compression;
using System.Text;

namespace Pbr.Upscale;

/// <summary>A tensor of a PyTorch checkpoint, as float32, contiguous.</summary>
public sealed record Tensor(string Name, long[] Shape, float[] Data);

/// <summary>
/// Reads a PyTorch <c>.pth</c> state dict without Python. The pickle is run by a restricted machine that knows only
/// <c>collections.OrderedDict</c>, <c>torch._utils._rebuild_tensor_v2</c> and the torch storage types; any other global is refused,
/// because a pickle file can otherwise run code. Both layouts are read: the ZIP archive (<c>data.pkl</c> + <c>data/&lt;key&gt;</c>)
/// and the old one (magic, protocol, system info and state dict pickles, the storage key list, then per key an int64 count and raw
/// little-endian data).
/// <para><b>Abandoned</b> (2026-12-17): the AI upscale is far too slow to ship (README "Abandoned: AI upscaling"). Kept for reference; do not build on it.</para>
/// </summary>
public static class PthReader
{
    sealed record Global(string Module, string Name);
    sealed record StorageRef(string Key, string Type);
    sealed record TensorRef(StorageRef Storage, long Offset, long[] Shape, long[] Stride);
    sealed class PyDict : List<KeyValuePair<object, object?>> { }
    sealed class Mark { public static readonly Mark Instance = new(); }

    static readonly HashSet<string> AllowedGlobals =
    [
        "collections.OrderedDict", "torch._utils._rebuild_tensor_v2",
        "torch.FloatStorage", "torch.HalfStorage", "torch.DoubleStorage", "torch.BFloat16Storage",
    ];

    public static List<Tensor> Read(string path)
    {
        using var fs = File.OpenRead(path);
        Span<byte> head = stackalloc byte[4];
        fs.ReadExactly(head);
        fs.Position = 0;
        return head[0] == 'P' && head[1] == 'K' ? ReadZip(fs) : ReadLegacy(fs);
    }

    static List<Tensor> ReadZip(Stream fs)
    {
        using var zip = new ZipArchive(fs, ZipArchiveMode.Read);
        var pkl = zip.Entries.First(e => e.FullName.EndsWith("/data.pkl") || e.FullName == "data.pkl");
        string prefix = pkl.FullName[..^"data.pkl".Length];
        object? root;
        using (var s = pkl.Open()) root = new Unpickler(ToMemory(s)).Load();
        var storages = new Dictionary<string, byte[]>();
        byte[] Storage(StorageRef r)
        {
            if (!storages.TryGetValue(r.Key, out var b))
            {
                using var s = zip.GetEntry(prefix + "data/" + r.Key)!.Open();
                storages[r.Key] = b = ToMemory(s).ToArray();
            }
            return b;
        }
        return Collect(root, Storage);
    }

    static List<Tensor> ReadLegacy(Stream fs)
    {
        var br = new BinaryReader(fs);
        new Unpickler(fs).Load(); // magic number
        new Unpickler(fs).Load(); // protocol version
        new Unpickler(fs).Load(); // system info
        object? root = new Unpickler(fs).Load();
        var keys = (List<object?>)new Unpickler(fs).Load()!;
        var storages = new Dictionary<string, byte[]>();
        // The storage types are only known from the tensors; read sizes per key in order, element size from the first reference.
        var types = new Dictionary<string, string>();
        void Scan(object? o)
        {
            if (o is TensorRef t) types[t.Storage.Key] = t.Storage.Type;
            else if (o is PyDict d) foreach (var kv in d) Scan(kv.Value);
        }
        Scan(root);
        foreach (string key in keys.Cast<string>())
        {
            long count = br.ReadInt64();
            int elem = ElementSize(types.GetValueOrDefault(key, "FloatStorage"));
            storages[key] = br.ReadBytes(checked((int)(count * elem)));
        }
        return Collect(root, r => storages[r.Key]);
    }

    static int ElementSize(string type) => type switch
    {
        "FloatStorage" => 4, "HalfStorage" => 2, "BFloat16Storage" => 2, "DoubleStorage" => 8,
        _ => throw new InvalidDataException($"storage type {type} not supported"),
    };

    static List<Tensor> Collect(object? root, Func<StorageRef, byte[]> storage)
    {
        if (root is PyDict outer && outer.Any(kv => kv.Key is "params_ema" or "params" or "state_dict") )
            root = outer.First(kv => kv.Key is "params_ema" or "params" or "state_dict").Value;
        if (root is not PyDict dict) throw new InvalidDataException("the checkpoint holds no state dict");
        var list = new List<Tensor>();
        foreach (var (k, v) in dict)
        {
            if (v is not TensorRef t) continue;
            long n = t.Shape.Aggregate(1L, (a, b) => a * b);
            for (int i = t.Shape.Length - 1, expect = 1; i >= 0; expect *= (int)t.Shape[i], i--)
                if (t.Shape[i] > 1 && t.Stride[i] != expect) throw new InvalidDataException($"{k} is not contiguous");
            var bytes = storage(t.Storage);
            var data = new float[n];
            switch (t.Storage.Type)
            {
                case "FloatStorage":
                    Buffer.BlockCopy(bytes, checked((int)(t.Offset * 4)), data, 0, checked((int)(n * 4)));
                    break;
                case "HalfStorage":
                    for (long i = 0; i < n; i++) data[i] = (float)BitConverter.ToHalf(bytes, (int)((t.Offset + i) * 2));
                    break;
                case "BFloat16Storage":
                    for (long i = 0; i < n; i++) data[i] = BitConverter.Int32BitsToSingle(BitConverter.ToUInt16(bytes, (int)((t.Offset + i) * 2)) << 16);
                    break;
                case "DoubleStorage":
                    for (long i = 0; i < n; i++) data[i] = (float)BitConverter.ToDouble(bytes, (int)((t.Offset + i) * 8));
                    break;
            }
            list.Add(new Tensor((string)k, t.Shape, data));
        }
        return list;
    }

    static MemoryStream ToMemory(Stream s) { var m = new MemoryStream(); s.CopyTo(m); m.Position = 0; return m; }

    sealed class Unpickler(Stream s)
    {
        readonly BinaryReader r = new(s, Encoding.UTF8, leaveOpen: true);
        readonly List<object?> stack = [];
        readonly Dictionary<long, object?> memo = [];

        object? Pop() { var o = stack[^1]; stack.RemoveAt(stack.Count - 1); return o; }
        List<object?> PopMark()
        {
            int m = stack.FindLastIndex(o => o is Mark);
            var items = stack.GetRange(m + 1, stack.Count - m - 1);
            stack.RemoveRange(m, stack.Count - m);
            return items;
        }
        string Line() { var sb = new StringBuilder(); int c; while ((c = r.ReadByte()) != '\n') sb.Append((char)c); return sb.ToString(); }

        public object? Load()
        {
            while (true)
            {
                byte op = r.ReadByte();
                switch (op)
                {
                    case 0x80: r.ReadByte(); break;                                   // PROTO
                    case 0x95: r.ReadInt64(); break;                                  // FRAME
                    case (byte)'.': return Pop();                                     // STOP
                    case (byte)'(': stack.Add(Mark.Instance); break;                  // MARK
                    case (byte)'}': stack.Add(new PyDict()); break;                   // EMPTY_DICT
                    case (byte)']': stack.Add(new List<object?>()); break;            // EMPTY_LIST
                    case (byte)')': stack.Add(Array.Empty<object?>()); break;         // EMPTY_TUPLE
                    case (byte)'N': stack.Add(null); break;
                    case 0x88: stack.Add(true); break;
                    case 0x89: stack.Add(false); break;
                    case (byte)'J': stack.Add((long)r.ReadInt32()); break;            // BININT
                    case (byte)'K': stack.Add((long)r.ReadByte()); break;             // BININT1
                    case (byte)'M': stack.Add((long)r.ReadUInt16()); break;           // BININT2
                    case 0x8a:                                                        // LONG1
                    {
                        int n = r.ReadByte(); var b = r.ReadBytes(n);
                        long v = 0; for (int i = n - 1; i >= 0; i--) v = (v << 8) | b[i];
                        if (n > 0 && n < 8 && (b[n - 1] & 0x80) != 0) v -= 1L << (8 * n);
                        stack.Add(v); break;
                    }
                    case (byte)'G': { var b = r.ReadBytes(8); Array.Reverse(b); stack.Add(BitConverter.ToDouble(b)); break; }
                    case (byte)'X': stack.Add(Encoding.UTF8.GetString(r.ReadBytes(r.ReadInt32()))); break;
                    case 0x8c: stack.Add(Encoding.UTF8.GetString(r.ReadBytes(r.ReadByte()))); break;
                    case (byte)'U': stack.Add(Encoding.Latin1.GetString(r.ReadBytes(r.ReadByte()))); break;
                    case (byte)'T': stack.Add(Encoding.Latin1.GetString(r.ReadBytes(r.ReadInt32()))); break;
                    case (byte)'C': stack.Add(r.ReadBytes(r.ReadByte())); break;
                    case (byte)'B': stack.Add(r.ReadBytes(r.ReadInt32())); break;
                    case (byte)'q': memo[r.ReadByte()] = stack[^1]; break;            // BINPUT
                    case (byte)'r': memo[r.ReadUInt32()] = stack[^1]; break;          // LONG_BINPUT
                    case 0x94: memo[memo.Count] = stack[^1]; break;                   // MEMOIZE
                    case (byte)'h': stack.Add(memo[r.ReadByte()]); break;             // BINGET
                    case (byte)'j': stack.Add(memo[r.ReadUInt32()]); break;           // LONG_BINGET
                    case (byte)'t': stack.Add(PopMark().ToArray()); break;            // TUPLE
                    case 0x85: stack.Add(new[] { Pop() }); break;
                    case 0x86: { var b = Pop(); var a = Pop(); stack.Add(new[] { a, b }); break; }
                    case 0x87: { var c = Pop(); var b = Pop(); var a = Pop(); stack.Add(new[] { a, b, c }); break; }
                    case (byte)'c': stack.Add(MakeGlobal(Line(), Line())); break;     // GLOBAL
                    case 0x93: { var n = (string)Pop()!; var m = (string)Pop()!; stack.Add(MakeGlobal(m, n)); break; }
                    case (byte)'Q': stack.Add(PersistentLoad((object?[])Pop()!)); break; // BINPERSID
                    case (byte)'R': { var args = (object?[])Pop()!; var f = (Global)Pop()!; stack.Add(Call(f, args)); break; }
                    case (byte)'b': Pop(); break;                                     // BUILD: state of an OrderedDict (_metadata), ignored
                    case (byte)'s': { var v = Pop(); var k = Pop()!; ((PyDict)stack[^1]!).Add(new(k, v)); break; }
                    case (byte)'u':
                    {
                        var items = PopMark(); var d = (PyDict)stack[^1]!;
                        for (int i = 0; i < items.Count; i += 2) d.Add(new(items[i]!, items[i + 1]));
                        break;
                    }
                    case (byte)'a': { var v = Pop(); ((List<object?>)stack[^1]!).Add(v); break; }
                    case (byte)'e': { var items = PopMark(); ((List<object?>)stack[^1]!).AddRange(items); break; }
                    default: throw new InvalidDataException($"pickle opcode 0x{op:x2} at {s.Position - 1} is not allowed");
                }
            }
        }

        static Global MakeGlobal(string module, string name)
        {
            if (!AllowedGlobals.Contains(module + "." + name))
                throw new InvalidDataException($"the checkpoint refers to {module}.{name}, which is not allowed");
            return new Global(module, name);
        }

        static StorageRef PersistentLoad(object?[] pid)
        {
            // ('storage', storage type, key, location, size[, view metadata])
            if (pid.Length < 5 || (string?)pid[0] != "storage" || pid[1] is not Global type)
                throw new InvalidDataException("unknown persistent id");
            return new StorageRef((string)pid[2]!, type.Name);
        }

        static object Call(Global f, object?[] args)
        {
            switch (f.Module + "." + f.Name)
            {
                case "collections.OrderedDict": return new PyDict();
                case "torch._utils._rebuild_tensor_v2":
                    return new TensorRef((StorageRef)args[0]!, (long)args[1]!,
                        ((object?[])args[2]!).Select(o => (long)o!).ToArray(), ((object?[])args[3]!).Select(o => (long)o!).ToArray());
                default: throw new InvalidDataException($"{f.Module}.{f.Name} may not be called");
            }
        }
    }
}
