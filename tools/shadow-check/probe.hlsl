// Compile the same wave functions the replacement uses, with a synthetic depth tile.
#include "../../fusion-vodka/upstream/shaders/replace/559d9f0184e15fe3.compute.hlsl"

RWStructuredBuffer<uint> result : register(u0);

[WaveSize(32)]
[numthreads(32, 1, 1)]
void probe(uint3 group : SV_GroupID)
{
    uint lane = WaveGetLaneIndex();
    uint id = group.x;
    uint mode = (id >> 1) & 7u;
    uint y = lane >> 2;
    uint x = ((lane & 3u) << 1) | ((id ^ y) & 1u);
    uint2 origin = uint2(8 * (1 + id % 7), 8 * (1 + id / 7));
    uint2 other = shadowPartner(origin + uint2(x, y)) - origin;
    bool lit = ((x * 17 + y * 11 + (id >> 4)) % 5) < 2;
    float depth = 1.0f;
    if (mode == 0) lit = false;
    if (mode == 1) lit = true;
    if (mode == 2 && x >= 4) depth = 4.0f;
    if (mode == 3 && (x == 7 || y == 7)) depth = 0.0f;
    if (mode == 4) lit = y == 7;
    if (mode == 5) depth = (x < 4 ? 1.015625f : 1.03125f);
    uint bits = f32tof16(lit ? depth : -depth);
    if (mode == 6) bits = (lane & 1u) ? 0x7c00u : 0x7e00u;
    if (mode == 7) bits = 0;
    float bias = (id >> 4) * 0.125f;
    float traced = lit ? 1.0f : bias;
    float fill = shadowFill(bits, other, 1.0f, traced, bias);
    uint base = id * 64;
    // Nonzero lane marker reveals stale/unwritten pixels even for fully dark tiles.
    result[base + y * 8 + x] = ((lane + 1) << 16) | 256u | uint(round(traced * 240.0f));
    result[base + other.y * 8 + other.x] = ((lane + 1) << 16) | uint(round(fill * 240.0f));
}
