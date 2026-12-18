// SPDX-License-Identifier: GPL-3.0-only
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace CurveAlign.WorkloadHelper;

internal sealed unsafe class HeavyRenderKernel : IDisposable
{
    private const int VectorBytes = 32;
    private const int PageBytes = 4096;
    private const int PacketsPerTile = 32;
    private const int BvhDepth = 7;
    private readonly nint _memory;
    private readonly ulong _allocatedBytes;
    private readonly int _workerCount;
    private readonly BvhNode[] _nodes;
    private bool _disposed;

    public HeavyRenderKernel(ulong allocatedBytes, int workerCount)
    {
        if (!Avx2.IsSupported || !Fma.IsSupported)
        {
            throw new PlatformNotSupportedException(
                "The heavy render workload requires AVX2 and FMA3.");
        }
        if (allocatedBytes < HeavyWorkloadProfile.MinimumBytes ||
            allocatedBytes > HeavyWorkloadProfile.MaximumBytes ||
            allocatedBytes % VectorBytes != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(allocatedBytes));
        }
        ArgumentOutOfRangeException.ThrowIfLessThan(workerCount, 1);

        _allocatedBytes = allocatedBytes;
        _workerCount = workerCount;
        _memory = (nint)NativeMemory.AlignedAlloc(
            (nuint)allocatedBytes,
            VectorBytes);
        if (_memory == 0)
        {
            throw new InvalidOperationException(
                $"Could not allocate {allocatedBytes} bytes for the heavy workload.");
        }

        try
        {
            InitializeSharedTexture();
            _nodes = CreateBvh();
        }
        catch
        {
            NativeMemory.AlignedFree((void*)_memory);
            throw;
        }
    }

    public void InitializeWorkerScratch(
        int workerIndex,
        CancellationToken cancellationToken)
    {
        var range = WorkerScratchRange(workerIndex);
        var memory = (byte*)_memory;
        for (ulong offset = range.Start; offset < range.End; offset += PageBytes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            memory[(nint)offset] = (byte)(workerIndex ^ (int)(offset >> 12));
        }
    }

    public long ExecuteTile(int workerIndex, long tileIndex)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var accumulator = Vector256<float>.Zero;
        var seed = Mix(
            unchecked((uint)tileIndex) ^
            unchecked((uint)(workerIndex + 1) * 0x9E3779B9u));
        Span<int> stack = stackalloc int[32];

        for (var packet = 0; packet < PacketsPerTile; packet++)
        {
            seed = Mix(seed + unchecked((uint)packet * 0x85EBCA6Bu));
            var rayX = CreateRayLanes(seed, 0x68E31DA4u);
            var rayY = CreateRayLanes(seed ^ 0xB5297A4Du, 0x1B56C4E9u);
            var rayZ = Vector256.Create(1.0f);
            var originX = Vector256<float>.Zero;
            var originY = Vector256<float>.Zero;
            var originZ = Vector256.Create(-3.0f);
            var inverseX = Avx.Divide(Vector256.Create(1.0f), rayX);
            var inverseY = Avx.Divide(Vector256.Create(1.0f), rayY);
            var inverseZ = rayZ;
            var stackLength = 1;
            stack[0] = 0;

            while (stackLength > 0)
            {
                var nodeIndex = stack[--stackLength];
                ref readonly var node = ref _nodes[nodeIndex];
                if (!Intersects(
                        node,
                        originX,
                        originY,
                        originZ,
                        inverseX,
                        inverseY,
                        inverseZ))
                {
                    continue;
                }

                if (node.LeftIndex >= 0)
                {
                    stack[stackLength++] = node.RightIndex;
                    stack[stackLength++] = node.LeftIndex;
                    continue;
                }

                var texture = LoadTexture(seed, node.MaterialIndex, packet);
                var normalX = Vector256.Create(node.NormalX);
                var normalY = Vector256.Create(node.NormalY);
                var normalZ = Vector256.Create(node.NormalZ);
                var lighting = Fma.MultiplyAdd(
                    rayX,
                    normalX,
                    Avx.Multiply(rayY, normalY));
                lighting = Fma.MultiplyAdd(rayZ, normalZ, lighting);
                lighting = Avx.Max(lighting, Vector256.Create(0.05f));
                var shaded = Fma.MultiplyAdd(
                    texture,
                    lighting,
                    Vector256.Create(node.Emission));
                accumulator = Fma.MultiplyAdd(
                    shaded,
                    Vector256.Create(0.6180339f),
                    accumulator);
            }
        }

        var checksum = Collapse(accumulator, seed);
        StoreChecksum(workerIndex, tileIndex, checksum);
        return checksum;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        NativeMemory.AlignedFree((void*)_memory);
    }

    private void InitializeSharedTexture()
    {
        var values = (uint*)_memory;
        var count = HeavyWorkloadProfile.SharedBytes / sizeof(uint);
        var state = 0xC001D00Du;
        for (ulong index = 0; index < count; index++)
        {
            state = Mix(state + unchecked((uint)index));
            values[(nint)index] = 0x3F000000u | (state & 0x007FFFFFu);
        }
    }

    private Vector256<float> LoadTexture(
        uint seed,
        int materialIndex,
        int packet)
    {
        var vectorCount = HeavyWorkloadProfile.SharedBytes / VectorBytes;
        var mixed = Mix(
            seed ^
            unchecked((uint)materialIndex * 0x27D4EB2Du) ^
            unchecked((uint)packet * 0x165667B1u));
        var vectorIndex = (ulong)mixed % vectorCount;
        return Avx.LoadVector256(
            (float*)((byte*)_memory + (nint)(vectorIndex * VectorBytes)));
    }

    private void StoreChecksum(int workerIndex, long tileIndex, long checksum)
    {
        var range = WorkerScratchRange(workerIndex);
        var slotCount = (range.End - range.Start) / sizeof(long);
        var slot = unchecked((ulong)tileIndex) % slotCount;
        var pointer = (long*)((byte*)_memory + (nint)range.Start);
        Volatile.Write(ref pointer[(nint)slot], checksum);
    }

    private MemoryRange WorkerScratchRange(int workerIndex)
    {
        if (workerIndex < 0 || workerIndex >= _workerCount)
            throw new ArgumentOutOfRangeException(nameof(workerIndex));
        var scratchBytes = _allocatedBytes - HeavyWorkloadProfile.SharedBytes;
        var start = HeavyWorkloadProfile.SharedBytes +
            scratchBytes * (ulong)workerIndex / (ulong)_workerCount;
        var end = HeavyWorkloadProfile.SharedBytes +
            scratchBytes * (ulong)(workerIndex + 1) / (ulong)_workerCount;
        start = AlignUp(start, VectorBytes);
        end -= end % VectorBytes;
        if (end <= start)
            throw new InvalidOperationException("A heavy-workload scratch slice is empty.");
        return new MemoryRange(start, end);
    }

    private static bool Intersects(
        in BvhNode node,
        Vector256<float> originX,
        Vector256<float> originY,
        Vector256<float> originZ,
        Vector256<float> inverseX,
        Vector256<float> inverseY,
        Vector256<float> inverseZ)
    {
        var tx1 = Avx.Multiply(
            Avx.Subtract(Vector256.Create(node.MinX), originX),
            inverseX);
        var tx2 = Avx.Multiply(
            Avx.Subtract(Vector256.Create(node.MaxX), originX),
            inverseX);
        var ty1 = Avx.Multiply(
            Avx.Subtract(Vector256.Create(node.MinY), originY),
            inverseY);
        var ty2 = Avx.Multiply(
            Avx.Subtract(Vector256.Create(node.MaxY), originY),
            inverseY);
        var tz1 = Avx.Multiply(
            Avx.Subtract(Vector256.Create(node.MinZ), originZ),
            inverseZ);
        var tz2 = Avx.Multiply(
            Avx.Subtract(Vector256.Create(node.MaxZ), originZ),
            inverseZ);
        var minimum = Avx.Max(
            Avx.Max(Avx.Min(tx1, tx2), Avx.Min(ty1, ty2)),
            Avx.Min(tz1, tz2));
        var maximum = Avx.Min(
            Avx.Min(Avx.Max(tx1, tx2), Avx.Max(ty1, ty2)),
            Avx.Max(tz1, tz2));
        var visible = Avx.CompareGreaterThan(
            maximum,
            Avx.Max(minimum, Vector256<float>.Zero));
        return Avx.MoveMask(visible) != 0;
    }

    private static Vector256<float> CreateRayLanes(uint seed, uint stride)
    {
        Span<float> lanes = stackalloc float[8];
        for (var lane = 0; lane < lanes.Length; lane++)
        {
            var value = Mix(seed + unchecked((uint)lane * stride));
            lanes[lane] = ((value & 0xFFFFu) / 65535.0f - 0.5f) * 0.8f;
            if (MathF.Abs(lanes[lane]) < 0.015625f)
                lanes[lane] = 0.015625f;
        }
        fixed (float* pointer = lanes)
            return Avx.LoadVector256(pointer);
    }

    private static long Collapse(Vector256<float> value, uint seed)
    {
        Span<float> lanes = stackalloc float[8];
        fixed (float* pointer = lanes)
            Avx.Store(pointer, value);
        var checksum = unchecked((long)seed | ((long)seed << 32));
        for (var lane = 0; lane < lanes.Length; lane++)
        {
            checksum = unchecked(
                checksum * 6364136223846793005L +
                BitConverter.SingleToInt32Bits(lanes[lane]));
        }
        return checksum;
    }

    private static BvhNode[] CreateBvh()
    {
        var nodes = new BvhNode[(1 << (BvhDepth + 1)) - 1];
        BuildNode(
            nodes,
            index: 0,
            depth: 0,
            minX: -1.2f,
            minY: -1.2f,
            minZ: -1.0f,
            maxX: 1.2f,
            maxY: 1.2f,
            maxZ: 1.0f);
        return nodes;
    }

    private static void BuildNode(
        BvhNode[] nodes,
        int index,
        int depth,
        float minX,
        float minY,
        float minZ,
        float maxX,
        float maxY,
        float maxZ)
    {
        if (depth == BvhDepth)
        {
            var material = unchecked((index * 1103515245 + 12345) & 0x7FFFFFFF);
            var nx = ((material & 0xFF) / 127.5f) - 1.0f;
            var ny = (((material >> 8) & 0xFF) / 127.5f) - 1.0f;
            var nz = 0.25f + ((material >> 16) & 0x7F) / 169.0f;
            nodes[index] = new BvhNode(
                minX,
                minY,
                minZ,
                maxX,
                maxY,
                maxZ,
                -1,
                -1,
                material,
                nx,
                ny,
                nz,
                (material & 0x1F) / 1024.0f);
            return;
        }

        var left = checked(index * 2 + 1);
        var right = checked(index * 2 + 2);
        nodes[index] = new BvhNode(
            minX,
            minY,
            minZ,
            maxX,
            maxY,
            maxZ,
            left,
            right,
            0,
            0,
            0,
            1,
            0);
        var overlap = 0.025f;
        switch (depth % 3)
        {
            case 0:
                var middleX = (minX + maxX) * 0.5f;
                BuildNode(nodes, left, depth + 1, minX, minY, minZ,
                    middleX + overlap, maxY, maxZ);
                BuildNode(nodes, right, depth + 1, middleX - overlap, minY, minZ,
                    maxX, maxY, maxZ);
                break;
            case 1:
                var middleY = (minY + maxY) * 0.5f;
                BuildNode(nodes, left, depth + 1, minX, minY, minZ,
                    maxX, middleY + overlap, maxZ);
                BuildNode(nodes, right, depth + 1, minX, middleY - overlap, minZ,
                    maxX, maxY, maxZ);
                break;
            default:
                var middleZ = (minZ + maxZ) * 0.5f;
                BuildNode(nodes, left, depth + 1, minX, minY, minZ,
                    maxX, maxY, middleZ + overlap);
                BuildNode(nodes, right, depth + 1, minX, minY, middleZ - overlap,
                    maxX, maxY, maxZ);
                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint Mix(uint value)
    {
        value ^= value >> 16;
        value *= 0x7FEB352Du;
        value ^= value >> 15;
        value *= 0x846CA68Bu;
        return value ^ (value >> 16);
    }

    private static ulong AlignUp(ulong value, ulong alignment) =>
        checked((value + alignment - 1) / alignment * alignment);

    private readonly record struct MemoryRange(ulong Start, ulong End);

    private readonly record struct BvhNode(
        float MinX,
        float MinY,
        float MinZ,
        float MaxX,
        float MaxY,
        float MaxZ,
        int LeftIndex,
        int RightIndex,
        int MaterialIndex,
        float NormalX,
        float NormalY,
        float NormalZ,
        float Emission);
}
