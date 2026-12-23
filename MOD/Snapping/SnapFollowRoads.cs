using Colossal.Collections;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using System;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace ExtraDetailingTools.Snapping
{
    // Follow Roads (object tool, Line / Curve modes), Burst compatible: snaps the control point along the side of a road.
    // The road is kept in m_SnapSource (unused by the vanilla object tool): m_CurvePosition is on the SideCurve (0 to 2),
    // m_Offset is the distance from the middle of the road, positive on the left side.
    // ObjectToolFollowRoadsPatch rebuilds the same path from it to place the objects.
    public static class SnapFollowRoads
    {
        // Objects on the bridges: disabled for now, the line crosses them without objects like the intersections.
        // Not a const: the disabled code would give unreachable code warnings.
        public static readonly bool kObjectsOnBridges = false;

        // Max distance between the cursor and the snapped position, outside of the road.
        public const float kSnapDistance = 8f;
        // Same, once the first point is on the road: easier to keep than to find.
        public const float kLockDistance = 16f;
        // The offset can't go past the middle of the road, the side would be lost.
        public const float kMinSideOffset = 0.01f;

        // Roads above or below each other: the height difference with the cursor counts as a distance past the margin,
        // and past the max one it is another road.
        private const float kHeightMargin = 2f;
        private const float kMaxHeightDifference = 6f;
        // To read the height of the road next to its side, not right on it.
        private const float kSurfaceInset = 0.1f;

        // On m_CurvePosition: closer than that to 0 or 2, the point is at the end of the road.
        private const float kEndMargin = 0.002f;
        private const float kAlignStep = MathF.PI / 4f;

        public struct Result
        {
            public Entity m_Edge;
            public float3 m_Position;
            public float2 m_Direction;
            public float m_CurvePosition;
            public float m_Offset;
            public float m_Distance;
            public float m_HalfWidth;   // Of the road, the offset can't go further than that on it.
            public bool m_Elevated;     // On a bridge: m_Position has the height of the road, not the terrain one.

            // Heading with the road always on the left, so an object faces the road the same way on both sides.
            public float Yaw => m_Offset > 0f ? GetYaw(-m_Direction) : GetYaw(m_Direction);
        }

        // Side of a road as the game draws it (one curve per half of the road, between the intersections), moved sideways.
        // Each point is moved along its own normal: moving a whole bezier drifts in the bends.
        public struct SideCurve
        {
            public Bezier4x3 m_Start;
            public Bezier4x3 m_End;
            public float m_LeftOffset;  // At t = 0.
            public float m_LeftSlope;   // Change of the offset per unit of t.
            public float m_HeightOffset;

            // t: 0 to 1 on the first half, 1 to 2 on the second one.
            public float3 GetPosition(float t)
            {
                Bezier4x3 half = GetHalf(t, out float halfT);
                float3 position = MathUtils.Position(half, halfT);
                position.xz += MathUtils.Left(GetDirection(half, halfT)) * (m_LeftOffset + m_LeftSlope * t);
                position.y += m_HeightOffset;
                return position;
            }

            public float2 GetDirection(float t)
            {
                Bezier4x3 half = GetHalf(t, out float halfT);
                float2 direction = GetDirection(half, halfT);
                if (m_LeftSlope == 0f) return direction;
                float speed = math.length(MathUtils.Tangent(half, halfT).xz);
                return math.normalizesafe(direction * speed + MathUtils.Left(direction) * m_LeftSlope, direction);
            }

            // The offset goes evenly from one value to the other between two positions of the curve.
            public void SetLeftOffsets(float2 range, float2 leftOffsets)
            {
                float length = range.y - range.x;
                m_LeftSlope = math.abs(length) > 0.0001f ? (leftOffsets.y - leftOffsets.x) / length : 0f;
                m_LeftOffset = leftOffsets.x - m_LeftSlope * range.x;
            }

            // The offset doesn't matter: a point of the road side and its moved one are on the same normal.
            public float GetClosest(float2 position)
            {
                float startDistance = MathUtils.Distance(m_Start.xz, position, out float startT);
                float endDistance = MathUtils.Distance(m_End.xz, position, out float endT);
                return startDistance <= endDistance ? startT : 1f + endT;
            }

            private Bezier4x3 GetHalf(float t, out float halfT)
            {
                bool start = t < 1f;
                halfT = math.saturate(start ? t : t - 1f);
                return start ? m_Start : m_End;
            }

            private static float2 GetDirection(Bezier4x3 half, float t)
            {
                float2 chord = math.normalizesafe(half.d.xz - half.a.xz, new float2(0f, 1f));
                return math.normalizesafe(MathUtils.Tangent(half, t).xz, chord);
            }
        }

        // sideOffset: signed distance from the middle of the road (positive on the left), as in m_SnapSource.
        public static SideCurve GetSideCurve(ref SnapContext context, Entity edge, EdgeGeometry geometry, NetCompositionData compositionData, float sideOffset)
        {
            SideCurve curve = GetSideCurve(geometry, compositionData, sideOffset);
            // On the ground the objects go on the terrain, the height isn't used.
            if (!IsElevated(compositionData)
                || !context.m_CompositionData.TryGetComponent(edge, out Composition composition)
                || !context.m_PrefabCompositionPieces.TryGetBuffer(composition.m_Edge, out DynamicBuffer<NetCompositionPiece> pieces)) return curve;

            // The geometry has no sidewalk or curb. The section is the same all along the road: one point is enough.
            float inside = math.max(kMinSideOffset, math.min(math.abs(sideOffset), compositionData.m_Width * 0.5f - kSurfaceInset));
            float3 position = GetSideCurve(geometry, compositionData, sideOffset > 0f ? inside : -inside).GetPosition(0.5f);
            if (NetUtils.TryGetSurfaceHeight(geometry, compositionData, pieces, ref context.m_PrefabNetPieceData, position, out float height))
            {
                curve.m_HeightOffset = height - position.y;
            }
            return curve;
        }

        private static SideCurve GetSideCurve(EdgeGeometry geometry, NetCompositionData compositionData, float sideOffset)
        {
            bool left = sideOffset > 0f;
            return new SideCurve
            {
                m_Start = left ? geometry.m_Start.m_Left : geometry.m_Start.m_Right,
                m_End = left ? geometry.m_End.m_Left : geometry.m_End.m_Right,
                m_LeftOffset = GetLeftOffset(compositionData, sideOffset),
            };
        }

        // From the side of the road the curve is made of, positive on the left. sideOffset: from the middle of the road.
        public static float GetLeftOffset(NetCompositionData compositionData, float sideOffset)
        {
            float outward = math.abs(sideOffset) - compositionData.m_Width * 0.5f;
            return sideOffset > 0f ? outward : -outward;
        }

        public static bool IsElevated(NetCompositionData compositionData)
            => (compositionData.m_Flags.m_General & CompositionFlags.General.Elevated) != 0;

        // On the ground or on a bridge, not in a tunnel.
        private static bool IsRoad(NetData netData, NetCompositionData compositionData)
        {
            return (netData.m_RequiredLayers & (Layer.Road | Layer.PublicTransportRoad)) != Layer.None
                && (compositionData.m_Flags.m_General & CompositionFlags.General.Tunnel) == 0;
        }

        // A road the line can follow, with its composition.
        public static bool TryGetRoad(ref SnapContext context, ref ComponentLookup<Temp> tempData, Entity edge, out EdgeGeometry geometry, out NetCompositionData compositionData)
        {
            geometry = default;
            compositionData = default;
            return !tempData.HasComponent(edge) && !context.m_HiddenData.HasComponent(edge)
                && context.m_EdgeGeometryData.TryGetComponent(edge, out geometry)
                && context.m_CompositionData.TryGetComponent(edge, out Composition composition)
                && context.m_PrefabCompositionData.TryGetComponent(composition.m_Edge, out compositionData)
                && context.m_PrefabRefData.TryGetComponent(edge, out PrefabRef prefabRef)
                && context.m_PrefabNetData.TryGetComponent(prefabRef.m_Prefab, out NetData netData)
                && IsRoad(netData, compositionData);
        }

        // side: 1 for the left of the road, -1 for the right. offset: from the side of the road.
        public static float GetSideOffset(NetCompositionData compositionData, float side, float offset)
            => side * math.max(kMinSideOffset, compositionData.m_Width * 0.5f + offset);

        // locked: first point of the line. When it is on a road, the line goes on along the connected roads (FollowRoadsRoute),
        // always on the same side: the result is on the side the line reaches, not on the one under the cursor.
        public static bool Snap(ref SnapContext context, ref ComponentLookup<Temp> tempData, NativeQuadTree<Entity, QuadTreeBoundsXZ> netSearchTree,
            float offset, float3 hitPosition, ControlPoint.SnapSource locked, out Result result)
        {
            bool started = locked.m_Entity != Entity.Null;
            // Past the ends of the road, the next one may be closer.
            if (started && TryEdge(ref context, ref tempData, locked.m_Entity, hitPosition, offset, locked.m_Offset, kLockDistance, kMaxHeightDifference, out result)
                && result.m_CurvePosition > kEndMargin && result.m_CurvePosition < 2f - kEndMargin)
            {
                return true;
            }

            float maxDistance = started ? kLockDistance : kSnapDistance;
            float range = math.max(0f, offset) + maxDistance;
            Iterator iterator = new Iterator
            {
                m_Context = context,
                m_TempData = tempData,
                m_Bounds = new Bounds2(hitPosition.xz - range, hitPosition.xz + range),
                m_Position = hitPosition,
                m_Offset = offset,
                m_MaxDistance = maxDistance,
                m_Started = started,
            };
            iterator.m_Best.m_Distance = float.MaxValue;
            netSearchTree.Iterate(ref iterator);

            result = iterator.m_Best;
            if (!started) return result.m_Edge != Entity.Null;

            if (result.m_Edge != Entity.Null)
            {
                NativeList<FollowRoadsRoute.Step> steps = new NativeList<FollowRoadsRoute.Step>(16, Allocator.Temp);
                bool connected = FollowRoadsRoute.Find(ref context, ref tempData, locked, result.m_Edge, result.m_CurvePosition, 0f, ref steps, out float side);
                steps.Dispose();
                if (connected) return TryEdge(ref context, ref tempData, result.m_Edge, hitPosition, offset, side, float.MaxValue, float.MaxValue, out result);
            }
            // Next to a bridge, the cursor is on the terrain below: the height doesn't matter to stay on the same road.
            return TryEdge(ref context, ref tempData, locked.m_Entity, hitPosition, offset, locked.m_Offset, kLockDistance, float.MaxValue, out result);
        }

        private static bool TryEdge(ref SnapContext context, ref ComponentLookup<Temp> tempData, Entity edge, float3 hitPosition, float offset, float lockedSide, float maxDistance, float maxHeightDifference, out Result result)
        {
            float2 position = hitPosition.xz;
            result = default;
            if (!context.m_CurveData.TryGetComponent(edge, out Curve curveData)
                || !TryGetRoad(ref context, ref tempData, edge, out EdgeGeometry geometry, out NetCompositionData compositionData)) return false;

            Bezier4x3 center = curveData.m_Bezier;
            MathUtils.Distance(center.xz, position, out float centerT);
            float2 centerTangent = MathUtils.Tangent(center, centerT).xz;
            if (!MathUtils.TryNormalize(ref centerTangent)) return false;

            // Signed distance from the middle of the road, which isn't always its curve.
            float2 toCursor = position - MathUtils.Position(center, centerT).xz;
            float lateral = math.dot(MathUtils.Left(centerTangent), toCursor) - compositionData.m_MiddleOffset;
            float side = math.select(-1f, 1f, (lockedSide != 0f ? lockedSide : lateral) >= 0f);
            float halfWidth = compositionData.m_Width * 0.5f;
            float sideOffset = GetSideOffset(compositionData, side, offset);

            SideCurve curve = GetSideCurve(ref context, edge, geometry, compositionData, sideOffset);
            float t = curve.GetClosest(position);
            float3 snapped = curve.GetPosition(t);
            float2 direction = curve.GetDirection(t);

            float distance = math.distance(snapped.xz, position);
            bool onRoad = math.length(toCursor) <= halfWidth + math.abs(compositionData.m_MiddleOffset);
            if (!onRoad && distance > maxDistance) return false;
            float heightDifference = math.abs(snapped.y - hitPosition.y);
            if (heightDifference > maxHeightDifference) return false;

            result.m_Edge = edge;
            result.m_Position = snapped;
            result.m_Direction = direction;
            result.m_CurvePosition = t;
            result.m_Offset = sideOffset;
            result.m_Distance = distance + math.max(0f, heightDifference - kHeightMargin);
            result.m_HalfWidth = halfWidth;
            result.m_Elevated = IsElevated(compositionData);
            return true;
        }

        public static float GetYaw(float2 direction) => math.atan2(direction.x, direction.y);

        // Upright rotation, turned from the heading fromYaw to toYaw. aligned: also on the closest 45 degrees step of toYaw.
        public static quaternion TurnRotation(quaternion rotation, float fromYaw, float toYaw, bool aligned)
        {
            float2 forward = math.forward(rotation).xz;
            if (!MathUtils.TryNormalize(ref forward)) return rotation;

            float relative = GetYaw(forward) - fromYaw;
            if (aligned) relative = math.round(relative / kAlignStep) * kAlignStep;
            return quaternion.RotateY(toYaw + relative);
        }

        private struct Iterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public SnapContext m_Context;
            public ComponentLookup<Temp> m_TempData;
            public Bounds2 m_Bounds;
            public float3 m_Position;
            public float m_Offset;
            public float m_MaxDistance;
            public bool m_Started;
            public Result m_Best;

            public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, m_Bounds);

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (!MathUtils.Intersect(bounds.m_Bounds.xz, m_Bounds)) return;
                if (TryEdge(ref m_Context, ref m_TempData, entity, m_Position, m_Offset, 0f, m_MaxDistance, float.MaxValue, out Result result)
                    // The first point only goes on a bridge from the bridge itself, not from the ground below.
                    && (m_Started || !result.m_Elevated || (kObjectsOnBridges && math.abs(result.m_Position.y - m_Position.y) <= kMaxHeightDifference))
                    && result.m_Distance < m_Best.m_Distance)
                {
                    m_Best = result;
                }
            }
        }
    }
}
