using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace ExtraDetailingTools.Snapping
{
    // Evenly spaced positions along the side of the roads of a route, and the straight lines / fitted curves of the vanilla object tool that match them.
    public class FollowRoadsPath
    {
        // A piece of the path the vanilla CreateCurve reproduces: Count objects from the object First.
        public struct Chunk
        {
            public int First;
            public int Count;
            public float2 Middle;       // Second control point, same as the start for a straight line.
            public float Spacing;       // Distance that gives exactly Count objects.
        }

        // A piece of the line shown while placing.
        public struct GuideCurve
        {
            public Bezier4x3 Curve;
            public bool Skipped;
            public bool Elevated;
        }

        // Along one road, or between two of them.
        private struct Piece
        {
            public SnapFollowRoads.SideCurve Curve;
            public float2 Range;        // Reversed when the line goes against the road.
            public bool Reversed;
            public bool Skipped;        // Across another road, or on a bridge without kObjectsOnBridges: no objects.
            public bool Elevated;       // On a bridge: the objects and the guide take the height of the piece, not the terrain one.

            public float3 GetPosition(float fraction) => Curve.GetPosition(math.lerp(Range.x, Range.y, fraction));

            public float2 GetDirection(float fraction)
            {
                float2 direction = Curve.GetDirection(math.lerp(Range.x, Range.y, fraction));
                return Reversed ? -direction : direction;
            }
        }

        private const int kSamples = 128;       // Per piece.
        private const int kTrimSamples = 48;
        private const int kGuideCurves = 4;     // Per half of a road.
        private const int kMaxChunk = 32;       // Every object of a chunk is checked.
        private const float kMaxPositionError = 0.1f;
        private const float kMinDirectionDot = 0.9994f; // 2 degrees

        private readonly List<Piece> m_Pieces = new List<Piece>();
        private float[] m_Lengths;              // From the start to each sample.
        private float3[] m_Positions;
        private float2[] m_Directions;
        private bool[] m_Skipped;
        private bool[] m_Elevated;

        public int Count => m_Positions.Length;

        public float Length { get; private set; }

        public float3 Middle { get; private set; }

        private FollowRoadsPath() { }

        // offsets: from the side of the roads, at the start and at the end of the line. distance: between the objects.
        public static bool TryCreate(ref SnapContext context, ref ComponentLookup<Temp> tempData, NativeList<FollowRoadsRoute.Step> steps,
            ControlPoint.SnapSource start, ControlPoint.SnapSource end, float2 offsets, float distance, out FollowRoadsPath path)
        {
            path = new FollowRoadsPath();
            float routeSide = (start.m_Offset > 0f ? 1f : -1f) * steps[0].Sign;
            int previous = -1;

            // The offset changes evenly along the roads.
            float totalLength = 0f;
            for (int i = 0; i < steps.Length; i++) totalLength += GetLength(ref context, steps, i, start, end);
            float length = 0f;

            for (int i = 0; i < steps.Length; i++)
            {
                FollowRoadsRoute.Step step = steps[i];
                if (!SnapFollowRoads.TryGetRoad(ref context, ref tempData, step.m_Edge, out EdgeGeometry geometry, out NetCompositionData compositionData)) return false;

                float2 lengths = new float2(length, length + GetLength(ref context, steps, i, start, end));
                length = lengths.y;
                float2 stepOffsets = totalLength > 0f ? math.lerp(offsets.x, offsets.y, lengths / totalLength) : offsets;
                // Each road limits the offset to its own middle.
                float side = routeSide * step.Sign;
                float startOffset = SnapFollowRoads.GetSideOffset(compositionData, side, stepOffsets.x);
                float endOffset = SnapFollowRoads.GetSideOffset(compositionData, side, stepOffsets.y);

                bool elevated = SnapFollowRoads.IsElevated(compositionData);
                Piece piece = new Piece
                {
                    Curve = SnapFollowRoads.GetSideCurve(ref context, step.m_Edge, geometry, compositionData, (startOffset + endOffset) * 0.5f),
                    Range = step.m_Forward ? new float2(0f, 2f) : new float2(2f, 0f),
                    Reversed = !step.m_Forward,
                    Skipped = elevated && !SnapFollowRoads.kObjectsOnBridges,
                    Elevated = elevated,
                };
                if (i == 0) piece.Range.x = start.m_CurvePosition;
                if (i == steps.Length - 1) piece.Range.y = end.m_CurvePosition;
                if (startOffset != endOffset)
                {
                    piece.Curve.SetLeftOffsets(piece.Range, new float2(
                        SnapFollowRoads.GetLeftOffset(compositionData, startOffset),
                        SnapFollowRoads.GetLeftOffset(compositionData, endOffset)));
                }

                if (i > 0) path.Connect(previous, ref piece, FollowRoadsRoute.IsCrossing(ref context, steps[i - 1], step, routeSide));
                previous = path.m_Pieces.Count;
                path.m_Pieces.Add(piece);
            }

            path.PlaceObjects(distance);
            return true;
        }

        // Length followed on a road of the route.
        private static float GetLength(ref SnapContext context, NativeList<FollowRoadsRoute.Step> steps, int index, ControlPoint.SnapSource start, ControlPoint.SnapSource end)
        {
            FollowRoadsRoute.Step step = steps[index];
            if (!context.m_CurveData.TryGetComponent(step.m_Edge, out Curve curve)) return 0f;
            // The curve positions go from 0 to 2.
            float from = index == 0 ? start.m_CurvePosition : step.m_Forward ? 0f : 2f;
            float to = index == steps.Length - 1 ? end.m_CurvePosition : step.m_Forward ? 2f : 0f;
            return curve.m_Length * math.abs(to - from) * 0.5f;
        }

        // Fills the space of the intersection between two roads.
        private void Connect(int previous, ref Piece next, bool crossing)
        {
            Piece from = m_Pieces[previous];
            float3 start = from.GetPosition(1f);
            float3 end = next.GetPosition(0f);
            float2 startDirection = from.GetDirection(1f);
            float2 endDirection = next.GetDirection(0f);
            float2 delta = end.xz - start.xz;
            if (math.length(delta) < 0.05f) return;

            // In a corner, both sides can go past each other once moved away from the roads: cut them where they meet.
            if (!crossing && (math.dot(delta, startDirection) < 0f || math.dot(delta, endDirection) < 0f))
            {
                if (TryTrim(ref from, ref next))
                {
                    m_Pieces[previous] = from;
                    return;
                }
                crossing = true;
            }

            Bezier4x3 curve = crossing
                ? NetUtils.StraightCurve(start, end)
                : NetUtils.FitCurve(start, ToFloat3(startDirection), ToFloat3(endDirection), end);
            bool elevated = from.Elevated || next.Elevated;
            bool skipped = crossing || (elevated && !SnapFollowRoads.kObjectsOnBridges);
            Piece piece = new Piece { Range = new float2(0f, 2f), Skipped = skipped, Elevated = elevated };
            MathUtils.Divide(curve, out piece.Curve.m_Start, out piece.Curve.m_End, 0.5f);
            m_Pieces.Add(piece);
        }

        private static bool TryTrim(ref Piece from, ref Piece next)
        {
            float2 fromStart = from.GetPosition(0f).xz;
            for (int i = 0; i < kTrimSamples; i++)
            {
                float2 fromEnd = from.GetPosition((i + 1f) / kTrimSamples).xz;
                float2 nextStart = next.GetPosition(0f).xz;
                for (int j = 0; j < kTrimSamples; j++)
                {
                    float2 nextEnd = next.GetPosition((j + 1f) / kTrimSamples).xz;
                    if (MathUtils.Intersect(new Line2.Segment(fromStart, fromEnd), new Line2.Segment(nextStart, nextEnd), out float2 t))
                    {
                        from.Range.y = math.lerp(from.Range.x, from.Range.y, (i + t.x) / kTrimSamples);
                        next.Range.x = math.lerp(next.Range.x, next.Range.y, (j + t.y) / kTrimSamples);
                        return true;
                    }
                    nextStart = nextEnd;
                }
                fromStart = fromEnd;
            }
            return false;
        }

        // Same count as the vanilla CreateCurve: the spacing is adjusted so the last object is on the end.
        private void PlaceObjects(float distance)
        {
            int samples = m_Pieces.Count * kSamples;
            float[] lengths = new float[samples + 1];
            for (int i = 0; i < samples; i++)
            {
                Piece piece = m_Pieces[i / kSamples];
                float2 a = piece.GetPosition((float)(i % kSamples) / kSamples).xz;
                float2 b = piece.GetPosition((i % kSamples + 1f) / kSamples).xz;
                lengths[i + 1] = lengths[i] + math.distance(a, b);
            }

            float length = lengths[samples];
            m_Lengths = lengths;
            Length = length;
            int middle = 0;
            while (middle < samples - 1 && lengths[middle + 1] < length * 0.5f) middle++;
            Middle = m_Pieces[middle / kSamples].GetPosition((middle % kSamples + 0.5f) / kSamples);

            int count = math.max(1, (int)(length / distance + 1.5f));
            float step = length / math.max(1, count - 1);
            m_Positions = new float3[count];
            m_Directions = new float2[count];
            m_Skipped = new bool[count];
            m_Elevated = new bool[count];

            int sample = 0;
            for (int i = 0; i < count; i++)
            {
                // Exactly on the end, whatever the rounding.
                float target = i > 0 && i == count - 1 ? length : i * step;
                Piece piece = GetPiece(target, ref sample, out float pieceFraction);
                m_Positions[i] = piece.GetPosition(pieceFraction);
                m_Directions[i] = piece.GetDirection(pieceFraction);
                m_Skipped[i] = piece.Skipped;
                m_Elevated[i] = piece.Elevated;
            }
        }

        // Piece at this length from the start. sample: where the last search ended, the lengths have to be asked in order.
        private Piece GetPiece(float target, ref int sample, out float pieceFraction)
        {
            while (sample < m_Lengths.Length - 2 && m_Lengths[sample + 1] < target) sample++;
            float size = m_Lengths[sample + 1] - m_Lengths[sample];
            float fraction = size > 0f ? math.saturate((target - m_Lengths[sample]) / size) : 0f;
            pieceFraction = (sample % kSamples + fraction) / kSamples;
            return m_Pieces[sample / kSamples];
        }

        // Dashes along the parts of the line that have objects, margin away from both ends of the line,
        // and other ones (Skipped) along the parts that have none. The overlay would start its dashes again on each curve.
        public void GetDashes(NativeList<GuideCurve> dashes, ref TerrainHeightData terrainHeightData, float margin, float dash, float gap, float skippedDash)
        {
            if (dash <= 0f || skippedDash <= 0f) return;

            int next;
            for (int first = 0; first < m_Pieces.Count; first = next)
            {
                next = first + 1;
                bool skipped = m_Pieces[first].Skipped;
                while (next < m_Pieces.Count && m_Pieces[next].Skipped == skipped) next++;

                float start = m_Lengths[first * kSamples];
                float end = m_Lengths[next * kSamples];
                if (skipped) AddDashes(dashes, ref terrainHeightData, first * kSamples, start, end, skippedDash, skippedDash, true);
                else AddDashes(dashes, ref terrainHeightData, first * kSamples, math.max(start, margin), math.min(end, Length - margin), dash, gap, false);
            }
        }

        // sample: first one of the part, so its start isn't taken on the piece before.
        private void AddDashes(NativeList<GuideCurve> dashes, ref TerrainHeightData terrainHeightData, int sample, float start, float end, float dash, float gap, bool skipped)
        {
            float length = end - start;
            if (length <= 0f) return;

            // Stretched a little to finish on a whole dash.
            int count = math.max(1, (int)math.round((length + gap) / (dash + gap)));
            float scale = length / (count * dash + (count - 1) * gap);
            for (int i = 0; i < count; i++)
            {
                float from = start + i * (dash + gap) * scale;
                Piece piece = GetPiece(from, ref sample, out float fraction);
                float3 dashStart = GetDashPosition(piece, fraction, ref terrainHeightData);
                float2 startDirection = piece.GetDirection(fraction);
                bool elevated = piece.Elevated;

                piece = GetPiece(math.min(from + dash * scale, end), ref sample, out fraction);
                GuideCurve guide = new GuideCurve
                {
                    Curve = CreateCurve(dashStart, startDirection, GetDashPosition(piece, fraction, ref terrainHeightData), piece.GetDirection(fraction)),
                    Skipped = skipped,
                    Elevated = elevated || piece.Elevated,
                };
                dashes.Add(in guide);
            }
        }

        // The dashes aren't projected on the terrain: they need its height.
        private static float3 GetDashPosition(Piece piece, float fraction, ref TerrainHeightData terrainHeightData)
        {
            float3 position = piece.GetPosition(fraction);
            if (!piece.Elevated) position.y = TerrainUtils.SampleHeight(ref terrainHeightData, position);
            return position;
        }

        // Only for short curves: the usual third of the length is enough to follow the bend.
        private static Bezier4x3 CreateCurve(float3 start, float2 startDirection, float3 end, float2 endDirection)
        {
            float handle = math.distance(start.xz, end.xz) / 3f;
            Bezier4x3 curve = new Bezier4x3(start, math.lerp(start, end, 1f / 3f), math.lerp(start, end, 2f / 3f), end);
            curve.b.xz = start.xz + startDirection * handle;
            curve.c.xz = end.xz - endDirection * handle;
            return curve;
        }

        // The parts of the line that have objects, as curves the overlay can draw.
        public void GetGuide(NativeList<GuideCurve> curves)
        {
            foreach (Piece piece in m_Pieces)
            {
                if (piece.Skipped) continue;
                // Both halves of a road are different curves.
                float range = piece.Range.y - piece.Range.x;
                float split = range != 0f ? (1f - piece.Range.x) / range : 0f;
                if (split > 0.001f && split < 0.999f)
                {
                    AddGuide(curves, piece, 0f, split, kGuideCurves);
                    AddGuide(curves, piece, split, 1f, kGuideCurves);
                }
                else
                {
                    AddGuide(curves, piece, 0f, 1f, kGuideCurves);
                }
            }
        }

        private static void AddGuide(NativeList<GuideCurve> curves, Piece piece, float from, float to, int count)
        {
            float3 start = piece.GetPosition(from);
            float2 startDirection = piece.GetDirection(from);
            for (int i = 1; i <= count; i++)
            {
                float fraction = math.lerp(from, to, (float)i / count);
                float3 end = piece.GetPosition(fraction);
                float2 endDirection = piece.GetDirection(fraction);
                GuideCurve guide = new GuideCurve { Curve = CreateCurve(start, startDirection, end, endDirection), Elevated = piece.Elevated };
                curves.Add(in guide);

                start = end;
                startDirection = endDirection;
            }
        }

        // The height is the one of the road, only meant for the elevated objects.
        public float3 GetPosition(int index) => m_Positions[index];

        public float2 GetDirection(int index) => m_Directions[index];

        // No object there, the line is crossing another road or a bridge.
        public bool IsSkipped(int index) => m_Skipped[index];

        // The object is on a bridge.
        public bool IsElevated(int index) => m_Elevated[index];

        // Longest piece from the object first, found by halving. A single object always works.
        // Always a single object on a bridge: the vanilla CreateCurve puts everything on the terrain.
        public Chunk GetChunk(int first)
        {
            int run = 0;
            while (IsOnGround(first) && first + run + 1 < Count && IsOnGround(first + run + 1)) run++;
            for (int intervals = math.min(run, kMaxChunk); intervals > 0; intervals /= 2)
            {
                if (TryStraight(first, intervals, out Chunk chunk) || TryCurve(first, intervals, out chunk)) return chunk;
            }
            return new Chunk { First = first, Count = 1, Middle = GetPosition(first).xz, Spacing = 1f };
        }

        private bool IsOnGround(int index) => !m_Skipped[index] && !m_Elevated[index];

        private bool TryStraight(int first, int intervals, out Chunk chunk)
        {
            float2 start = GetPosition(first).xz;
            float2 end = GetPosition(first + intervals).xz;
            chunk = new Chunk { First = first, Count = intervals + 1, Middle = start, Spacing = math.distance(start, end) / intervals };
            if (chunk.Spacing < 0.01f) return false;

            // The objects of a straight line all keep the rotation of the first one.
            float2 direction = GetDirection(first);
            for (int offset = 1; offset <= intervals; offset++)
            {
                if (!Matches(first + offset, math.lerp(start, end, (float)offset / intervals), direction)) return false;
            }
            return true;
        }

        private bool TryCurve(int first, int intervals, out Chunk chunk)
        {
            chunk = default;
            float2 start = GetPosition(first).xz;
            float2 end = GetPosition(first + intervals).xz;
            float2 startDirection = GetDirection(first);
            float2 endDirection = GetDirection(first + intervals);

            // The middle control point is where both tangents meet, ahead of the start and behind the end.
            float determinant = MathUtils.Determinant(startDirection, endDirection);
            if (math.abs(determinant) < 0.0001f) return false;
            float2 delta = end - start;
            float fromStart = MathUtils.Determinant(delta, endDirection) / determinant;
            float toEnd = MathUtils.Determinant(startDirection, delta) / determinant;
            if (fromStart < 0.01f || toEnd < 0.01f) return false;
            float2 middle = start + startDirection * fromStart;

            // Same curve as the vanilla CreateCurve.
            Bezier4x2 fitted = NetUtils.FitCurve(ToFloat3(start), ToFloat3(startDirection), ToFloat3(endDirection), ToFloat3(end)).xz;
            float length = MathUtils.Length(fitted);
            chunk = new Chunk { First = first, Count = intervals + 1, Middle = middle, Spacing = length / intervals };
            if (chunk.Spacing < 0.01f) return false;

            for (int offset = 1; offset <= intervals; offset++)
            {
                float t = 1f;
                Bounds1 range = new Bounds1(0f, 1f);
                if (offset < intervals && MathUtils.ClampLength(fitted, ref range, length * offset / intervals)) t = range.max;
                float2 direction = math.normalizesafe(MathUtils.Tangent(fitted, t), startDirection);
                if (!Matches(first + offset, MathUtils.Position(fitted, t), direction)) return false;
            }
            return true;
        }

        private bool Matches(int index, float2 position, float2 direction)
        {
            return math.distance(GetPosition(index).xz, position) <= kMaxPositionError
                && math.dot(GetDirection(index), direction) >= kMinDirectionDot;
        }

        private static float3 ToFloat3(float2 value) => new float3(value.x, 0f, value.y);
    }
}
