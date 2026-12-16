using System.Text;

namespace Pbr.Upscale;

/// <summary>
/// Builds the ONNX graph of the old ESRGAN RRDBNet (64 features, 23 blocks, 4x; tensor names <c>model.1.sub.0.RDB1.conv1.0.weight</c>
/// and so on) in code, with the weights of a checkpoint as initializers. Input <c>input</c> and output <c>output</c> are
/// 1xCxHxW (C = 3, or 4 for RGBA models, read from the weights), 0..1, with dynamic height and width. Ops: Conv, LeakyRelu, Concat, Mul, Add, Resize (nearest). Opset 17, float32.
/// <para><b>Abandoned</b> (2026-12-17): the AI upscale is far too slow to ship (README "Abandoned: AI upscaling"). Kept for reference; do not build on it.</para>
/// </summary>
public static class EsrganOnnx
{
    public static byte[] Build(IReadOnlyList<Tensor> weights)
    {
        var byName = weights.ToDictionary(t => t.Name);
        int blocks = Enumerable.Range(0, 64).Count(i => byName.ContainsKey($"model.1.sub.{i}.RDB1.conv1.0.weight"));
        if (blocks == 0 || !byName.ContainsKey("model.10.weight"))
            throw new InvalidDataException("not an old-layout 4x ESRGAN checkpoint (model.0 .. model.10)");

        var nodes = new List<byte[]>();
        int id = 0;
        string Out() => "t" + id++;
        string Node(string op, string[] inputs, params byte[][] attrs)
        {
            string o = Out();
            var n = new Pb();
            foreach (var i in inputs) n.Str(1, i);
            n.Str(2, o).Str(3, "n" + nodes.Count).Str(4, op);
            foreach (var a in attrs) n.Bytes(5, a);
            nodes.Add(n.ToArray());
            return o;
        }
        byte[] Ints(string name, params long[] v) { var a = new Pb().Str(1, name); foreach (var x in v) a.Varint(8, (ulong)x); return a.Varint(20, 7).ToArray(); }
        byte[] Int(string name, long v) => new Pb().Str(1, name).Varint(3, (ulong)v).Varint(20, 2).ToArray();
        byte[] Flt(string name, float v) => new Pb().Str(1, name).Float(2, v).Varint(20, 1).ToArray();
        byte[] Str(string name, string v) => new Pb().Str(1, name).Bytes(4, Encoding.UTF8.GetBytes(v)).Varint(20, 3).ToArray();

        string Conv(string x, string p) => Node("Conv", [x, p + ".weight", p + ".bias"], Ints("kernel_shape", 3, 3), Ints("pads", 1, 1, 1, 1));
        string Lrelu(string x) => Node("LeakyRelu", [x], Flt("alpha", 0.2f));
        string Concat(params string[] xs) => Node("Concat", xs, Int("axis", 1));
        string Scaled(string x) => Node("Mul", [x, "c_0_2"]);
        string Add(string a, string b) => Node("Add", [a, b]);
        string Up(string x) => Node("Resize", [x, "", "c_scales"], Str("mode", "nearest"),
            Str("coordinate_transformation_mode", "asymmetric"), Str("nearest_mode", "floor"));

        string Rdb(string x, string p)
        {
            string c1 = Lrelu(Conv(x, p + ".conv1.0"));
            string c2 = Lrelu(Conv(Concat(x, c1), p + ".conv2.0"));
            string c3 = Lrelu(Conv(Concat(x, c1, c2), p + ".conv3.0"));
            string c4 = Lrelu(Conv(Concat(x, c1, c2, c3), p + ".conv4.0"));
            string c5 = Conv(Concat(x, c1, c2, c3, c4), p + ".conv5.0");
            return Add(Scaled(c5), x);
        }

        string fea = Conv("input", "model.0");
        string trunk = fea;
        for (int b = 0; b < blocks; b++)
        {
            string p = $"model.1.sub.{b}";
            string r = Rdb(Rdb(Rdb(trunk, p + ".RDB1"), p + ".RDB2"), p + ".RDB3");
            trunk = Add(Scaled(r), trunk);
        }
        trunk = Conv(trunk, $"model.1.sub.{blocks}");
        string x2 = Add(fea, trunk);
        x2 = Lrelu(Conv(Up(x2), "model.3"));
        x2 = Lrelu(Conv(Up(x2), "model.6"));
        x2 = Lrelu(Conv(x2, "model.8"));
        string last = Conv(x2, "model.10");
        // rename the last output to "output"
        var lastNode = new Pb();
        lastNode.Str(1, last).Str(2, "output").Str(3, "out").Str(4, "Identity");
        nodes.Add(lastNode.ToArray());

        var graph = new Pb();
        foreach (var n in nodes) graph.Bytes(1, n);
        graph.Str(2, "esrgan");
        foreach (var t in weights) graph.Bytes(5, TensorProto(t.Name, t.Shape, t.Data));
        graph.Bytes(5, TensorProto("c_0_2", [], [0.2f]));
        graph.Bytes(5, TensorProto("c_scales", [4], [1, 1, 2, 2]));
        int inC = (int)byName["model.0.weight"].Shape[1], outC = (int)byName["model.10.weight"].Shape[0];
        graph.Bytes(11, ValueInfo("input", inC, "h", "w"));
        graph.Bytes(12, ValueInfo("output", outC, "H", "W"));

        return new Pb().Varint(1, 8).Str(2, "Pbr.Upscale").Bytes(7, graph.ToArray())
            .Bytes(8, new Pb().Str(1, "").Varint(2, 17).ToArray()).ToArray();
    }

    static byte[] TensorProto(string name, long[] dims, float[] data)
    {
        var t = new Pb();
        foreach (var d in dims) t.Varint(1, (ulong)d);
        t.Varint(2, 1).Str(8, name);
        var raw = new byte[data.Length * 4];
        Buffer.BlockCopy(data, 0, raw, 0, raw.Length);
        return t.Bytes(9, raw).ToArray();
    }

    static byte[] ValueInfo(string name, int channels, string h, string w)
    {
        var shape = new Pb()
            .Bytes(1, new Pb().Varint(1, 1).ToArray())
            .Bytes(1, new Pb().Varint(1, (ulong)channels).ToArray())
            .Bytes(1, new Pb().Str(2, h).ToArray())
            .Bytes(1, new Pb().Str(2, w).ToArray());
        var tensorType = new Pb().Varint(1, 1).Bytes(2, shape.ToArray());
        var type = new Pb().Bytes(1, tensorType.ToArray());
        return new Pb().Str(1, name).Bytes(2, type.ToArray()).ToArray();
    }

    /// <summary>A minimal protobuf writer: varints, fixed32 floats and length-delimited fields.</summary>
    sealed class Pb
    {
        readonly MemoryStream m = new();
        void Raw(ulong v) { while (v >= 0x80) { m.WriteByte((byte)(v | 0x80)); v >>= 7; } m.WriteByte((byte)v); }
        public Pb Varint(int field, ulong v) { Raw((ulong)(field << 3)); Raw(v); return this; }
        public Pb Float(int field, float v) { Raw((ulong)(field << 3 | 5)); m.Write(BitConverter.GetBytes(v)); return this; }
        public Pb Bytes(int field, byte[] b) { Raw((ulong)(field << 3 | 2)); Raw((ulong)b.Length); m.Write(b); return this; }
        public Pb Str(int field, string s) => Bytes(field, Encoding.UTF8.GetBytes(s));
        public byte[] ToArray() => m.ToArray();
    }
}
