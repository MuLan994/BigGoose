// GooseFG. 2x reconstruction, one owner per active motion texel.
// A is the previous picture, B the current one. Motion points back in time.
// Locations and displacements are normalized so the guides can change size
// independently. No scatter writes of colour or of floating-point vectors.
cbuffer FrameInfo : register(b0)
{
    uint2 motionSize, oldMotionSize;
    uint2 screen;
    float2 motionScale, oldMotionScale;
    float time;
    float priorRatio;  // B and A frame intervals, zero across cuts or timing discontinuities
    uint flags;
    float nearPlane, farPlane;
    uint indexBits;
    uint2 depthSize, oldDepthSize;
};
Texture2D<float4> oldImage : register(t0);
Texture2D<float4> newImage : register(t1);
Texture2D<float> newZ : register(t2);
Texture2D<float2> newMotion : register(t3);
Texture2D<float> oldZ : register(t4);
Texture2D<float2> oldMotion : register(t5);
Texture2D<float4> shownImage : register(t6);
RWBuffer<uint> owner : register(u1);
RWTexture2D<float4> result : register(u9);
SamplerState linearClamp : register(s0);

int2 texel(float2 uv, uint2 extent)
{
    return min(int2(saturate(uv) * extent), int2(extent) - 1);
}
float proximity(float z)
{
    return saturate((flags & 1) ? z : 1.0 - z);
}
bool validMotion(float2 m)
{
    return all(abs(m) < 2.0);
}
float2 displacement(uint2 pos)
{
    return newMotion.Load(int3(pos, 0)) * motionScale / motionSize;
}
float beforeZ(float2 uv) { return proximity(oldZ.Load(int3(texel(uv, oldDepthSize), 0))); }
float afterZ(float2 uv) { return proximity(newZ.Load(int3(texel(uv, depthSize), 0))); }
float2 prior(float2 uv)
{
    float2 m = oldMotion.Load(int3(texel(uv, oldMotionSize), 0)) * oldMotionScale / oldMotionSize;
    return validMotion(m) && validMotion(m * priorRatio) ? m * priorRatio : 0.0;
}
bool inside(float2 uv) { return all(uv >= 0.0) && all(uv < 1.0); }
float peak(float3 x) { return max(max(x.x, x.y), x.z); }
float difference(float3 a, float3 b)
{
    float d = peak(abs(a - b));
    return (flags & 2) ? d / max(1.0, max(peak(abs(a)), peak(abs(b)))) : d;
}
float relativeZ(float a, float b)
{
    return abs(a - b) / max(1e-5, max(a, b));
}
float3 previous(float2 uv) { return oldImage.SampleLevel(linearClamp, uv, 0).rgb; }
float3 current(float2 uv) { return newImage.SampleLevel(linearClamp, uv, 0).rgb; }
#if PASS == 0
[numthreads(8,8,1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (all(id.xy < motionSize))
        owner[id.y * motionSize.x + id.x] = 0;
}
#elif PASS == 1
// One atomic election, even on GPUs without 64-bit atomics. Use the available
// high bits for logarithmic depth and motion confidence.
// The low bits are an injective source ID. Never truncate the ID to a tile.
void elect(uint2 source, float2 m, float z, uint direction)
{
    float2 projected = float2(source) + m * (0.5 * motionSize);
    int2 dest = int2(floor(projected + 0.5));
    if (any(dest < 0) || any(dest >= int2(motionSize))) return;
    uint depthMax = (1u << min(30u - indexBits, 16u)) - 1u;
    uint rank = 1u + uint(saturate(log2(1.0 + 65535.0 * z) / 16.0) * float(depthMax - 1u));
    // Equal depth: measured motion > confirmed image match > static >
    // occlusion prediction. Even tags sample A, odd tags sample B.
    uint token = (((rank << 2u) | direction) << indexBits) | (source.y * motionSize.x + source.x);
    InterlockedMax(owner[dest.y * motionSize.x + dest.x], token);
}
[numthreads(8,8,1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (any(id.xy >= motionSize)) return;
    float2 uv = (float2(id.xy) + 0.5) / motionSize;
    float2 m = displacement(id.xy);
    float zB = afterZ(uv);
    if (validMotion(m))
    {
        bool moving = any(abs(m * screen) > 0.75);
        // A zero at the advancing edge may mean missing guidance. Do not
        // stamp the new silhouette at B if the two surfaces disagree.
        if (moving || priorRatio == 0.0 || zB <= beforeZ(uv) * 1.25 + 1e-5)
            elect(id.xy, m, zB, moving ? 3u : 1u);
    }

    // A moving surface may have no vector in B because another object
    // crossed in front of it, or because thin geometry lost its motion.
    float2 old = prior(uv);
    float2 predicted = uv - old;
    if (any(abs(old * screen) > 1.0) && inside(predicted))
    {
        float z = beforeZ(uv);
        float targetZ = afterZ(predicted);
        float2 measured = displacement(texel(predicted, motionSize));
        if (targetZ > z * 1.25 + 1e-5)
            elect(id.xy, -old, z, 0u);
        else if (relativeZ(targetZ,z) < 0.12 && all(abs(measured * screen) <= 0.75))
        {
            // Only promote a temporal prediction when the hidden detail
            // really is at its predicted screen position in the new frame.
            float3 ref = previous(uv);
            if (difference(ref, current(predicted)) < 0.095)
                elect(id.xy, -old, z, 2u);
        }
    }
}
#elif PASS == 2

// Local image-space evidence for specular or translucent details which do
// not follow the underlying geometry. Look for a short symmetric match;
// compare the colour at the centre and at two points across the same edge.
// Prefer the geometric reconstruction unless the match is much stronger.
float3 residual(float2 uv, float3 base, float3 a, float3 b, float error)
{
    float2 unit = 1.0 / screen;
    float threshold = max(0.025, 0.38 * error);
    float best = threshold;
    float3 chosen = base;
    // Try the dominant edge axis first. Use a fixed work bound.
    float gx = difference(previous(uv + float2(unit.x,0)), a) + difference(current(uv - float2(unit.x,0)), b);
    float gy = difference(previous(uv + float2(0,unit.y)), a) + difference(current(uv - float2(0,unit.y)), b);
    float2 axis = gx >= gy ? float2(unit.x,0) : float2(0,unit.y);
    [loop] for(int k = 0; k < 6; ++k)
    {
        float2 s = axis * ((k & 1) ? -1.0 : 1.0) * float(1 << (k >> 1));
        float3 p = previous(uv + s), q = current(uv - s);
        float cost = difference(p,q);
        if (cost < best)
        {
            float2 r = 2.0 * axis;
            cost += 0.5 * (difference(previous(uv+s+r),current(uv-s+r))
                         + difference(previous(uv+s-r),current(uv-s-r)));
            if (cost < best)
            {
                chosen = (p+q)*0.5;
                best = cost;
            }
        }
    }
    return lerp(base, chosen, saturate(1.0 - best / threshold));
}

// A flat patch matching itself proves little during a camera pan. Require
// local contrast in both endpoints before locking ink over a confident
// moving texture (road markings are particularly prone to false locks).
bool inkEdge(float2 uv, float3 a, float3 b, float drift)
{
    float2 r = 3.0 / screen;
    float contrast = min(0.16, 0.42 * drift);
    [unroll] for(int i = 0; i < 4; ++i)
    {
        float2 off = i < 2 ? float2(r.x,0) : float2(0,r.y);
        float2 q = uv + ((i & 1) ? off : -off);
        if (min(difference(previous(q),a),difference(current(q),b)) > contrast)
            return true;
    }
    return false;
}

// Guide cells can straddle a full-resolution outline. Test the nearest
// projected foreground from each axis against BOTH colour frames. Requiring
// a match one pixel inside the candidate avoids simply growing silhouettes.
uint neighbor(uint2 cell, int2 offset)
{
    uint2 q = uint2(clamp(int2(cell) + offset, int2(0,0), int2(motionSize) - 1));
    return owner[q.y * motionSize.x + q.x];
}
uint2 sourceCell(uint key)
{
    uint address = key & ((1u << indexBits) - 1u);
    return uint2(address % motionSize.x, address / motionSize.x);
}
bool refineEdge(float2 uv, uint2 cell, uint key, out float3 rgb)
{
    rgb = 0.0;
    // The coarser guide determines which side of a silhouette can be
    // under-covered. Motion can be full resolution while depth is half.
    float2 d = frac(uv * min(motionSize, depthSize)) - 0.5;
    int2 dx = int2(d.x >= 0 ? 1 : -1, 0), dy = int2(0, d.y >= 0 ? 1 : -1);
    uint nx = neighbor(cell,dx), ny = neighbor(cell,dy);
    uint best = max(nx,ny);
    if ((best >> (indexBits+2)) <= (key >> (indexBits+2))) return false;
    uint2 src = sourceCell(best);
    float2 origin = (float2(src)+0.5)/motionSize;
    uint tag = (best >> indexBits) & 3u;
    if (tag == 0u) return false;
    float2 m = tag == 2u ? prior(origin) : displacement(src);
    float2 left = uv + 0.5 * m, right = uv - 0.5 * m;
    if (!inside(left) || !inside(right)) return false;
    // Full-resolution motion can reject a neighbouring edge even when
    // coarse depth gives the same value to both sides of that edge.
    if (tag == 3u && all(motionSize >= screen) &&
        any(abs((displacement(texel(right,motionSize)) - m) * screen) > 1.5)) return false;
    float3 pa = previous(left), pb = current(right);
    if (difference(pa,pb) > 0.065) return false;
    float2 stepUV = float2(best == nx ? dx : dy) / screen;
    if (max(difference(pa,previous(left+stepUV)), difference(pb,current(right+stepUV))) > 0.085)
        return false;
    rgb = 0.5*(pa+pb);
    return true;
}

// A projected colour tap can hit a thin foreground object even when
// nearest-neighbour depth still says "background". Inspect the two guide
// samples on its side of the texel, never interpolate across the depth jump.
bool nearOccluder(float2 uv, float z, bool fromA)
{
    float2 size = fromA ? oldDepthSize : depthSize;
    float2 d = sign(frac(uv*size) - 0.5) / size;
    float2 x = uv + float2(d.x,0), y = uv + float2(0,d.y);
    float other = fromA ? max(beforeZ(x),beforeZ(y)) : max(afterZ(x),afterZ(y));
    return other > z * 1.25 + 1e-5;
}

[numthreads(8,8,1)]
void main(uint3 id : SV_DispatchThreadID)
{
    if (any(id.xy >= screen)) return;
    int2 p = int2(id.xy);
    float4 b = newImage.Load(int3(p, 0));
    // In this mode both history pictures contain only the scene. The
    // current composite supplies stationary UI and its anti-aliased edges.
    // Use the final pixel as-is: a translucent HUD is already blended.
    [branch] if ((flags & 8u) != 0u)
    {
        float4 shown = shownImage.Load(int3(p, 0));
        if (any(shown.rgb != b.rgb) || (flags & 4u) != 0u)
        {
            result[p] = shown;
            return;
        }
    }
    if ((flags & 4) != 0u) { result[p] = b; return; }

    float2 uv = (float2(p) + 0.5) / screen;
    uint2 cell = texel(uv, motionSize);
    uint key = owner[cell.y * motionSize.x + cell.x];
    float3 a = oldImage.Load(int3(p, 0)).rgb;
    [branch] if (any(screen > min(motionSize, depthSize)))
    {
        float3 edge;
        if (refineEdge(uv,cell,key,edge))
        {
            result[p] = float4(edge,b.a);
            return;
        }
    }
    if (key == 0u)
    {
        // Newly covered background. Follow its last known motion from A,
        // never a foreground vector copied from an adjacent tile.
        float2 old = prior(uv), now = displacement(cell);
        float2 guess = uv + 0.5 * old;
        float z = beforeZ(uv);
        float3 fill = afterZ(uv) <= z * 1.20 + 1e-5 ? b.rgb : a;
        // A hole on the moving road can project right onto the old car.
        // Never copy the nearer layer into this exposed background.
        if (priorRatio > 0.0 && inside(guess) && beforeZ(guess) <= z * 1.20 + 1e-5 &&
            !(any(oldDepthSize < screen) && nearOccluder(guess,z,true)))
            fill = previous(guess);
        if (!validMotion(now)) fill = b.rgb;
        else if (beforeZ(uv) > afterZ(uv) * 1.2 + 1e-5)
        {
            fill = b.rgb;
            // At a crossing, neither endpoint may contain the background.
            // Search just beyond the departing edge for a farther surface
            // that is stationary in both frames. Otherwise keep B.
            [branch] if (dot(old, now) < 0.0 && any(abs(now * screen) > 1.0))
            {
                float2 axis = normalize(old * screen) / screen;
                [loop] for (int i = 0; i < 8; ++i)
                {
                    float2 q = uv + axis * ((i & 1) ? -1.0 : 1.0) * float(2 << (i >> 1));
                    if (inside(q) && beforeZ(q) < afterZ(uv) * 0.8 &&
                        relativeZ(beforeZ(q), afterZ(q)) < 0.15 &&
                        difference(previous(q), current(q)) < 0.04)
                    {
                        fill = current(q);
                        break;
                    }
                }
            }
        }
        result[p] = float4(fill, b.a);
        return;
    }

    uint2 source = sourceCell(key);
    if (((key >> indexBits) & 1u) == 0u)
    {
        float2 origin = (float2(source) + 0.5) / motionSize;
        float2 offset = 0.5 * prior(origin);
        float2 pos = uv + offset;
        bool visible = inside(pos) && relativeZ(beforeZ(pos), beforeZ(origin)) < 0.18;
        // A temporal foreground candidate may cover only part of its cell.
        // If it misses the old silhouette, don't stamp B's advancing edge
        // in the gap. Both endpoints must corroborate the farther layer.
        [branch] if (!visible && inside(pos) && inside(uv - offset) &&
            beforeZ(pos) < beforeZ(origin) * 0.8 && relativeZ(beforeZ(pos), afterZ(uv-offset)) < 0.12)
        {
            float3 pa = previous(pos), pb = current(uv-offset);
            if (difference(pa,pb) < 0.035)
            {
                result[p] = float4(0.5 * (pa+pb), b.a);
                return;
            }
        }
        result[p] = visible ? float4(previous(pos), b.a) : b;
        return;
    }
    float2 motion = displacement(source);
    float2 posA = uv + 0.5 * motion, posB = uv - 0.5 * motion;
    float3 ca = previous(posA), cb = current(posB);
    float zA = beforeZ(posA), zB = afterZ(posB);
    float expected = afterZ((float2(source) + 0.5) / motionSize);
    float zaErr = relativeZ(zA, expected), zbErr = relativeZ(zB, expected);
    float3 colour = (ca + cb) * 0.5;
    float travel = length(motion * screen);
    float delta = difference(ca,cb);
    float fixedDelta = difference(a,b.rgb);
    bool validA = inside(posA) && zaErr < min(0.29, 0.16 + travel * 0.0015);
    bool validB = inside(posB) && zbErr < 0.18;
    [branch] if (delta > 0.08 && any(depthSize < screen))
    {
        bool rimA = nearOccluder(posA,zA,true);
        bool rimB = nearOccluder(posB,zB,false);
        if (rimA != rimB && validA && validB)
        {
            result[p] = float4(rimA ? cb : ca, b.a);
            return;
        }
    }
    bool stable = relativeZ(beforeZ(uv),afterZ(uv)) < 0.15;
    bool sameSurface = stable && relativeZ(afterZ(uv),expected) < 0.18;
    if (!validA || !validB)
    {
        // Do not blend the two sides of a silhouette.
        colour = validB ? cb : validA ? ca : b.rgb;
        // At a coarse cell's outer edge both projected taps can already
        // agree on background. Falling back to the unwarped B would
        // duplicate the foreground along the direction of travel.
        [branch] if (!validA && !validB && inside(posA) && inside(posB) &&
            zA < expected * 0.8 && relativeZ(zA,zB) < 0.12)
        {
            if (delta < 0.035) colour = 0.5 * (ca + cb);
            // On a moving background the two colours can differ despite
            // matching depth. Require consistent motion in both guides and
            // sample only a tap which survives the foreground occlusion.
            float2 ma = prior(posA), mb = displacement(texel(posB,motionSize));
            if (delta >= 0.035 && priorRatio > 0.0 && all(abs((ma-mb)*screen) < 1.0))
            {
                float2 qa = uv + 0.5 * ma, qb = uv - 0.5 * mb;
                if (inside(qb) && relativeZ(zB,afterZ(qb)) < 0.12) colour = current(qb);
                else if (inside(qa) && relativeZ(zA,beforeZ(qa)) < 0.12) colour = previous(qa);
            }
        }
    }
    else if (delta > 0.055)
    {
        // Compare in output pixels, including changes in guide resolution.
        float2 oldMove = prior(posA);
        float mismatch = length((oldMove - motion) * screen);
        float unreliable = priorRatio > 0.0 ? saturate((mismatch - 1.5) / (3.0 + 0.25 * travel)) : 1.0;
        // High-contrast mismatches (e.g. tail lights) should not leave two
        // half-strength copies. Bias toward the current reprojected sample
        // unless the independent screen-space checks below find a match.
        float reactive = saturate((delta - 0.10) * 3.0) * 0.86;
        colour = lerp(colour, cb, max(unreliable * saturate(delta * 5.0), reactive));
        bool search = sameSurface && delta > 0.15 && unreliable < 0.5;
        [branch] if (sameSurface && travel > 1.0 && delta > 0.15)
        {
            // A projected tap can borrow a stationary caption from another
            // pixel. Cross-check both endpoints before trusting the warp.
            float stillA = difference(ca, current(posA));
            float stillB = difference(cb, previous(posB));
            float limit = min(0.32, 0.45 * delta);
            bool stuckA = stillA < limit && stillA + 0.04 < stillB;
            bool stuckB = stillB < limit && stillB + 0.04 < stillA;
            search = search && !stuckA && !stuckB && fixedDelta > 0.08;
            if (stuckA || stuckB)
                colour = stuckA ? cb : ca;
            else if (max(stillA,stillB) < limit && fixedDelta < limit)
            {
                // Two persistent taps on the same plane: keep the one
                // supported by both central pixels, not a double exposure.
                float distA = max(difference(a,ca), difference(b.rgb,ca));
                float distB = max(difference(a,cb), difference(b.rgb,cb));
                if (min(distA,distB) < limit) colour = distA < distB ? ca : cb;
                search = false;
            }
        }
        [branch] if (search)
            colour = residual(uv, colour, a, b.rgb, delta);
    }

    // Lock screen-space ink and persistent highlights only on a stable
    // surface. A thin foreground crossing between endpoints must survive.
    if (validA && validB && sameSurface && travel > 0.5)
    {
        float3 anchor = 0.5 * (a + b.rgb);
        float drift = difference(anchor, colour);
        // A small difference after rejecting a borrowed tap is usually
        // background motion, even if two repeating texels happen to match.
        if (drift > max(0.025, delta * 0.48) && fixedDelta < min(0.32, drift * 0.72))
        {
            // Check that at least one neighbouring sample also persists,
            // so chance agreement along a moving edge does not stick.
            float2 unit = 1.0 / screen;
            float2 dx = float2(unit.x,0), dy = float2(0,unit.y);
            float support = min(difference(previous(uv+dx),current(uv+dx)),
                                difference(previous(uv+dy),current(uv+dy)));
            float lock = saturate((drift - fixedDelta - 0.012) * 14.0)
                       * saturate(1.0 - max(0.0, support - fixedDelta) * 3.0);
            // Text may be lighter or darker than the moving surface.
            bool overlay = delta > 0.05 ||
                (drift > 0.4 && max(difference(ca,current(posA)), difference(cb,previous(posB))) < 0.04);
            if (!overlay && drift > 0.28 && abs(peak(anchor) - peak(0.5*(ca+cb))) > 0.12)
                overlay = inkEdge(uv,a,b.rgb,drift) || (peak(anchor) > peak(colour) &&
                    max(difference(anchor,current(posA)), difference(anchor,previous(posB))) < 0.08);
            if (overlay)
                colour = lerp(colour, anchor, lock);
        }
    }
    result[p] = float4(colour,b.a);
}
#endif
