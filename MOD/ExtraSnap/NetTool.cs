using Colossal.Collections;
using Colossal.Mathematics;
using Colossal.UI.Binding;
using Game.Areas;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Zones;
using HarmonyLib;
using System;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using static ExtraDetailingTools.ExtraSnap.NetToolSystemExtraSnap;
using static Game.Tools.NetToolSystem;
using Transform = Game.Objects.Transform;

#if RELEASE
using Unity.Burst;
#endif

namespace ExtraDetailingTools.ExtraSnap
{
    // Object Edge: NetFences (fences, hedges) and editor lanes snap along the edges of props, buildings and surfaces.
    // The nets are left to vanilla NetSide.
    public class NetToolSystemExtraSnap : ExtraSnapBase<NetToolSystem, NetToolExtraSnap>
    {
        [Flags]
        public enum NetToolExtraSnap : uint
        {
            None,
            ObjectEdge      = 1 << 0,
            ALL             = uint.MaxValue,
        }

        [Flags]
        public enum ObjectEdgeTarget : uint
        {
            None,
            Objects         = 1 << 0,   // Props and buildings footprints.
            Surfaces        = 1 << 1,   // Surface areas.
            Default         = Objects | Surfaces,
        }

        protected override string SnapMethodName => "SnapControlPoints";

        readonly Traverse traverse;
        readonly WaterSystem m_WaterSystem;
        readonly TerrainSystem m_TerrainSystem;
        readonly Game.Objects.SearchSystem m_ObjectSearchSystem;
        readonly Game.Areas.SearchSystem m_AreaSearchSystem;

        ObjectEdgeTarget m_ObjectEdgeTargets = ObjectEdgeTarget.Default;

        readonly TriggerBinding<uint> m_ObjectEdgeTargetsBinding;

        public NetToolSystemExtraSnap() : base()
        {
            traverse = Traverse.Create(m_Tool);
            World world = World.DefaultGameObjectInjectionWorld;
            m_WaterSystem = world.GetOrCreateSystemManaged<WaterSystem>();
            m_TerrainSystem = world.GetOrCreateSystemManaged<TerrainSystem>();
            m_ObjectSearchSystem = world.GetOrCreateSystemManaged<Game.Objects.SearchSystem>();
            m_AreaSearchSystem = world.GetOrCreateSystemManaged<Game.Areas.SearchSystem>();
            m_SelectedSnap = NetToolExtraSnap.ALL;

            m_ObjectEdgeTargetsBinding = AddTriggerBinding<uint>("SetObjectEdgeTargets", (v) => SetObjectEdgeTargets((ObjectEdgeTarget)v));
        }

        private void SetObjectEdgeTargets(ObjectEdgeTarget v)
        {
            m_ObjectEdgeTargets = v;
            MarkDirty();
        }

        protected override void GetAvailableSnapMask(out NetToolExtraSnap onMask, out NetToolExtraSnap offMask)
        {
            onMask = NetToolExtraSnap.None;
            offMask = NetToolExtraSnap.None;

            NetPrefab prefab = m_Tool.prefab;
            if (prefab == null || m_Tool.actualMode == Mode.Replace || m_Tool.underground) return;

            if (m_Tool.lane != null || m_PrefabSystem.HasComponent<NetFenceData>(prefab))
            {
                onMask |= NetToolExtraSnap.ObjectEdge;
                offMask |= NetToolExtraSnap.ObjectEdge;
            }
        }

        // The edges come from the search trees, nothing to add to the raycast.
        protected override void InitializeRaycast() { }

        protected override JobHandle SnapControlPoint(JobHandle inputDeps)
        {
            if ((GetActualSnap() & NetToolExtraSnap.ObjectEdge) == NetToolExtraSnap.None || m_ObjectEdgeTargets == ObjectEdgeTarget.None)
                return inputDeps;

            NetPrefab prefab = m_Tool.prefab;
            if (prefab == null || m_Tool.actualMode == Mode.Replace) return inputDeps;

            m_PrefabSystem.TryGetComponentData<NetGeometryData>(prefab, out NetGeometryData netGeometryData);
            m_PrefabSystem.TryGetComponentData<PlaceableNetData>(prefab, out PlaceableNetData placeableNetData);

            float halfWidth = netGeometryData.m_DefaultWidth * 0.5f;
            NetLanePrefab lane = m_Tool.lane;
            if (lane != null && m_PrefabSystem.TryGetComponentData<NetLaneData>(lane, out NetLaneData netLaneData))
            {
                halfWidth = netLaneData.m_Width * 0.5f;
            }

            JobHandle jobHandle = IJobExtensions.Schedule(new SnapJob
            {
                m_Targets = m_ObjectEdgeTargets,
                m_Mode = m_Tool.actualMode,
                m_GeometryData = netGeometryData,
                m_PlaceableData = placeableNetData,
                m_HalfWidth = halfWidth,
                m_SideSnapOffset = m_Tool.sideSnapOffset,
                m_Elevation = m_Tool.elevation,
                m_ControlPoints = traverse.Field("m_ControlPoints").GetValue<NativeList<ControlPoint>>(),
                m_SnapLines = traverse.Field("m_SnapLines").GetValue<NativeList<SnapLine>>(),

                m_TempData = m_Tool.GetComponentLookup<Temp>(true),
                m_OwnerData = m_Tool.GetComponentLookup<Owner>(true),
                m_OverriddenData = m_Tool.GetComponentLookup<Overridden>(true),
                m_TransformData = m_Tool.GetComponentLookup<Transform>(true),
                m_PrefabRefData = m_Tool.GetComponentLookup<PrefabRef>(true),
                m_ObjectGeometryData = m_Tool.GetComponentLookup<ObjectGeometryData>(true),
                m_EdgeData = m_Tool.GetComponentLookup<Edge>(true),
                m_NodeData = m_Tool.GetComponentLookup<Game.Net.Node>(true),
                m_SurfaceData = m_Tool.GetComponentLookup<Game.Areas.Surface>(true),
                m_AreaNodes = m_Tool.GetBufferLookup<Game.Areas.Node>(true),
                m_AreaTriangles = m_Tool.GetBufferLookup<Triangle>(true),

                m_ObjectSearchTree = m_ObjectSearchSystem.GetStaticSearchTree(readOnly: true, out JobHandle objectDeps),
                m_AreaSearchTree = m_AreaSearchSystem.GetSearchTree(readOnly: true, out JobHandle areaDeps),
                m_TerrainHeightData = m_TerrainSystem.GetHeightData(),
                m_WaterSurfaceData = m_WaterSystem.GetSurfaceData(out JobHandle waterDeps),
            }, JobHandle.CombineDependencies(JobHandle.CombineDependencies(inputDeps, objectDeps), areaDeps, waterDeps));

            m_ObjectSearchSystem.AddStaticSearchTreeReader(jobHandle);
            m_AreaSearchSystem.AddSearchTreeReader(jobHandle);
            m_TerrainSystem.AddCPUHeightReader(jobHandle);
            m_WaterSystem.AddSurfaceReader(jobHandle);

            return jobHandle;
        }

        public override void OnWrite(IJsonWriter writer)
        {
            writer.PropertyName("ObjectEdgeTargets");
            writer.Write((uint)m_ObjectEdgeTargets);
        }

        // Snaps the control point at an offset from straight edges, curves and circles, like vanilla SnapNetSideCurve.
        private struct EdgeSnapper
        {
            public ControlPoint m_ControlPoint;     // Raw raycast hit in m_HitPosition.
            public ControlPoint m_Best;
            public float m_Offset;                  // Half width of the placed net + side snap offset.
            public float m_SnapDistance;
            public Bounds2 m_Bounds;
            public NativeList<SnapLine> m_SnapLines;

            // Vertical filter: the target must be around the cursor height (no prop on a roof, no bridge above).
            public bool IsAtHitHeight(Bounds3 bounds)
            {
                float y = m_ControlPoint.m_HitPosition.y;
                return y >= bounds.min.y - 2f && y <= bounds.max.y + 2f;
            }

            // Straight edge from a to b, interior: a point on the inner side.
            public void SnapSegment(float3 a, float3 b, float2 interior)
            {
                float2 dir = b.xz - a.xz;
                float length = math.length(dir);
                if (length < 0.01f) return;
                dir /= length;

                float2 hit = m_ControlPoint.m_HitPosition.xz;
                float2 right = MathUtils.Right(dir);
                float interiorSide = math.dot(interior - a.xz, right);
                if (math.abs(interiorSide) < 0.001f) return;
                float side = math.select(1f, -1f, interiorSide > 0f);
                // Cursor on the inner side: nothing (same as vanilla).
                if (math.dot(hit - a.xz, right) * side <= 0f) return;

                // Slides past the ends by the offset, to reach the corners of the offset outline.
                float along = math.dot(hit - a.xz, dir);
                if (along < -m_Offset - m_SnapDistance || along > length + m_Offset + m_SnapDistance) return;
                float edgeDistance = math.distance(hit, a.xz + dir * math.clamp(along, 0f, length));
                if (edgeDistance >= m_Offset + m_SnapDistance) return;

                float2 offset = right * (side * m_Offset);
                float2 position = a.xz + dir * math.clamp(along, -m_Offset, length + m_Offset) + offset;

                ControlPoint controlPoint = CreateControlPoint(position, dir);
                ToolUtils.AddSnapPosition(ref m_Best, controlPoint);

                float3 lineStart = new float3(0f, m_ControlPoint.m_HitPosition.y, 0f);
                float3 lineEnd = lineStart;
                lineStart.xz = a.xz - dir * m_Offset + offset;
                lineEnd.xz = b.xz + dir * m_Offset + offset;
                ToolUtils.AddSnapLine(ref m_Best, m_SnapLines, new SnapLine(controlPoint, NetUtils.StraightCurve(lineStart, lineEnd), (SnapLineFlags)0, 1f));
            }

            // Circular object.
            public void SnapCircle(float2 center, float radius)
            {
                float2 fromCenter = m_ControlPoint.m_HitPosition.xz - center;
                float distance = math.length(fromCenter);
                if (distance <= radius || distance < 0.001f || distance >= radius + m_Offset + m_SnapDistance) return;
                fromCenter /= distance;
                ControlPoint controlPoint = CreateControlPoint(center + fromCenter * (radius + m_Offset), MathUtils.Left(fromCenter));
                ToolUtils.AddSnapPosition(ref m_Best, controlPoint);
            }

            private ControlPoint CreateControlPoint(float2 position, float2 direction)
            {
                ControlPoint controlPoint = m_ControlPoint;
                controlPoint.m_OriginalEntity = Entity.Null;
                controlPoint.m_SnapSource = default;
                // At the cursor height: the height is computed after the snap, the target height must not change the priority.
                controlPoint.m_Position = new float3(position.x, m_ControlPoint.m_HitPosition.y, position.y);
                controlPoint.m_Direction = direction;
                controlPoint.m_SnapPriority = ToolUtils.CalculateSnapPriority(1f, 1f, 1f, m_ControlPoint.m_HitPosition, controlPoint.m_Position, controlPoint.m_Direction);
                return controlPoint;
            }
        }

        private struct ObjectIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public EdgeSnapper m_Snapper;

            [ReadOnly] public ComponentLookup<Temp> m_TempData;
            [ReadOnly] public ComponentLookup<Owner> m_OwnerData;
            [ReadOnly] public ComponentLookup<Overridden> m_OverriddenData;
            [ReadOnly] public ComponentLookup<Transform> m_TransformData;
            [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefData;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> m_ObjectGeometryData;
            [ReadOnly] public ComponentLookup<Edge> m_EdgeData;
            [ReadOnly] public ComponentLookup<Game.Net.Node> m_NodeData;

            public bool Intersect(QuadTreeBoundsXZ bounds)
            {
                // No NotOverridden mask test: a prop kept visible after an override (Anarchy) can keep a search tree entry
                // without that bit until it is updated. The Overridden component is checked in Iterate instead.
                return MathUtils.Intersect(bounds.m_Bounds.xz, m_Snapper.m_Bounds);
            }

            public void Iterate(QuadTreeBoundsXZ bounds, Entity item)
            {
                if (!Intersect(bounds) || !m_Snapper.IsAtHitHeight(bounds.m_Bounds)) return;
                // Previews (the sub objects of the placed net) and the road furniture (lights, signs, trees of the roads).
                if (m_TempData.HasComponent(item) || m_OverriddenData.HasComponent(item)) return;
                if (m_OwnerData.TryGetComponent(item, out Owner owner) && (m_EdgeData.HasComponent(owner.m_Owner) || m_NodeData.HasComponent(owner.m_Owner))) return;
                if (!m_TransformData.TryGetComponent(item, out Transform transform) || !m_PrefabRefData.TryGetComponent(item, out PrefabRef prefabRef)) return;
                if (!m_ObjectGeometryData.TryGetComponent(prefabRef.m_Prefab, out ObjectGeometryData geometryData)) return;
                // Markers, decals.
                if ((geometryData.m_Flags & Game.Objects.GeometryFlags.Physical) == 0) return;

                if ((geometryData.m_Flags & Game.Objects.GeometryFlags.Circular) != 0)
                {
                    m_Snapper.SnapCircle(transform.m_Position.xz, geometryData.m_Size.x * 0.5f);
                    return;
                }

                Quad3 corners = ObjectUtils.CalculateBaseCorners(transform.m_Position, transform.m_Rotation, geometryData.m_Bounds);
                float2 center = math.lerp(corners.a.xz, corners.c.xz, 0.5f);
                m_Snapper.SnapSegment(corners.a, corners.b, center);
                m_Snapper.SnapSegment(corners.b, corners.c, center);
                m_Snapper.SnapSegment(corners.c, corners.d, center);
                m_Snapper.SnapSegment(corners.d, corners.a, center);
            }
        }

        private struct AreaIterator : INativeQuadTreeIterator<AreaSearchItem, QuadTreeBoundsXZ>
        {
            public EdgeSnapper m_Snapper;

            [ReadOnly] public ComponentLookup<Temp> m_TempData;
            [ReadOnly] public ComponentLookup<Game.Areas.Surface> m_SurfaceData;
            [ReadOnly] public BufferLookup<Game.Areas.Node> m_Nodes;
            [ReadOnly] public BufferLookup<Triangle> m_Triangles;

            public bool Intersect(QuadTreeBoundsXZ bounds)
            {
                return MathUtils.Intersect(bounds.m_Bounds.xz, m_Snapper.m_Bounds);
            }

            public void Iterate(QuadTreeBoundsXZ bounds, AreaSearchItem item)
            {
                if (!Intersect(bounds)) return;
                if (!m_SurfaceData.HasComponent(item.m_Area) || m_TempData.HasComponent(item.m_Area)) return;
                if (!m_Nodes.TryGetBuffer(item.m_Area, out DynamicBuffer<Game.Areas.Node> nodes) || !m_Triangles.TryGetBuffer(item.m_Area, out DynamicBuffer<Triangle> triangles)) return;
                if (item.m_Triangle < 0 || item.m_Triangle >= triangles.Length) return;

                int3 indices = triangles[item.m_Triangle].m_Indices;
                int count = nodes.Length;
                // The triangle sides between two consecutive nodes are on the area outline.
                SnapSide(nodes, count, indices.x, indices.y, indices.z);
                SnapSide(nodes, count, indices.y, indices.z, indices.x);
                SnapSide(nodes, count, indices.z, indices.x, indices.y);
            }

            private void SnapSide(DynamicBuffer<Game.Areas.Node> nodes, int count, int a, int b, int interior)
            {
                if (b != (a + 1) % count && a != (b + 1) % count) return;
                m_Snapper.SnapSegment(nodes[a].m_Position, nodes[b].m_Position, nodes[interior].m_Position.xz);
            }
        }

#if RELEASE
        [BurstCompile]
#endif
        private struct SnapJob : IJob
        {
            [ReadOnly] public ObjectEdgeTarget m_Targets;
            [ReadOnly] public Mode m_Mode;
            [ReadOnly] public NetGeometryData m_GeometryData;
            [ReadOnly] public PlaceableNetData m_PlaceableData;
            [ReadOnly] public float m_HalfWidth;
            [ReadOnly] public float m_SideSnapOffset;
            [ReadOnly] public float m_Elevation;

            public NativeList<ControlPoint> m_ControlPoints;
            public NativeList<SnapLine> m_SnapLines;

            [ReadOnly] public ComponentLookup<Temp> m_TempData;
            [ReadOnly] public ComponentLookup<Owner> m_OwnerData;
            [ReadOnly] public ComponentLookup<Overridden> m_OverriddenData;
            [ReadOnly] public ComponentLookup<Transform> m_TransformData;
            [ReadOnly] public ComponentLookup<PrefabRef> m_PrefabRefData;
            [ReadOnly] public ComponentLookup<ObjectGeometryData> m_ObjectGeometryData;
            [ReadOnly] public ComponentLookup<Edge> m_EdgeData;
            [ReadOnly] public ComponentLookup<Game.Net.Node> m_NodeData;
            [ReadOnly] public ComponentLookup<Game.Areas.Surface> m_SurfaceData;
            [ReadOnly] public BufferLookup<Game.Areas.Node> m_AreaNodes;
            [ReadOnly] public BufferLookup<Triangle> m_AreaTriangles;

            [ReadOnly] public NativeQuadTree<Entity, QuadTreeBoundsXZ> m_ObjectSearchTree;
            [ReadOnly] public NativeQuadTree<AreaSearchItem, QuadTreeBoundsXZ> m_AreaSearchTree;
            [ReadOnly] public TerrainHeightData m_TerrainHeightData;
            [ReadOnly] public WaterSurfaceData<SurfaceWater> m_WaterSurfaceData;

            public void Execute()
            {
                if (m_Mode == Mode.Replace || m_ControlPoints.Length == 0) return;

                int last = m_ControlPoints.Length - 1;
                ControlPoint vanilla = m_ControlPoints[last];
                // Connecting to a net node (fence end, level 3): vanilla wins.
                // An edge (existing fence under or near the cursor) competes by priority: a small prop is often
                // within the snap distance of the fence already placed on its other side.
                if (m_NodeData.HasComponent(vanilla.m_OriginalEntity) || vanilla.m_SnapPriority.x >= 2f) return;

                float offset = m_HalfWidth + m_SideSnapOffset;
                float snapDistance = math.max(m_PlaceableData.m_SnapDistance, 4f);
                float range = offset + snapDistance;
                float2 hit = vanilla.m_HitPosition.xz;

                EdgeSnapper snapper = new EdgeSnapper
                {
                    m_ControlPoint = vanilla,
                    m_Best = vanilla,
                    m_Offset = offset,
                    m_SnapDistance = snapDistance,
                    m_Bounds = new Bounds2(hit - range, hit + range),
                    m_SnapLines = m_SnapLines,
                };

                if ((m_Targets & ObjectEdgeTarget.Objects) != 0)
                {
                    ObjectIterator iterator = new ObjectIterator
                    {
                        m_Snapper = snapper,
                        m_TempData = m_TempData,
                        m_OwnerData = m_OwnerData,
                        m_OverriddenData = m_OverriddenData,
                        m_TransformData = m_TransformData,
                        m_PrefabRefData = m_PrefabRefData,
                        m_ObjectGeometryData = m_ObjectGeometryData,
                        m_EdgeData = m_EdgeData,
                        m_NodeData = m_NodeData,
                    };
                    m_ObjectSearchTree.Iterate(ref iterator);
                    snapper = iterator.m_Snapper;
                }

                if ((m_Targets & ObjectEdgeTarget.Surfaces) != 0)
                {
                    AreaIterator iterator = new AreaIterator
                    {
                        m_Snapper = snapper,
                        m_TempData = m_TempData,
                        m_SurfaceData = m_SurfaceData,
                        m_Nodes = m_AreaNodes,
                        m_Triangles = m_AreaTriangles,
                    };
                    m_AreaSearchTree.Iterate(ref iterator);
                    snapper = iterator.m_Snapper;
                }

                ControlPoint best = snapper.m_Best;
                // No edge beat the vanilla snap.
                if (best.m_SnapPriority.Equals(vanilla.m_SnapPriority) && best.m_Position.Equals(vanilla.m_Position)) return;

                // An intersection with a vanilla snap line can carry its entity: the point is free.
                best.m_OriginalEntity = Entity.Null;
                best.m_SnapSource = default;
                best.m_ElementIndex = -1;
                best.m_HitPosition = vanilla.m_HitPosition;
                best.m_Elevation = vanilla.m_Elevation;

                // Same order as the vanilla SnapJob.
                if (m_Mode == Mode.Grid)
                {
                    AdjustMiddlePoint(ref best);
                    AdjustControlPointHeight(ref best);
                }
                else
                {
                    AdjustControlPointHeight(ref best);
                    if (m_Mode == Mode.Continuous)
                    {
                        AdjustMiddlePoint(ref best);
                    }
                }

                m_ControlPoints[last] = best;
            }

            // From the vanilla NetToolSystem.SnapJob.AdjustControlPointHeight, for a point without entity.
            private void AdjustControlPointHeight(ref ControlPoint bestSnapPosition)
            {
                if (m_Elevation < 0f)
                {
                    bestSnapPosition.m_Position.y = TerrainUtils.SampleHeight(ref m_TerrainHeightData, bestSnapPosition.m_Position) + m_Elevation;
                    return;
                }
                bestSnapPosition.m_Position.y = WaterUtils.SampleHeight(ref m_WaterSurfaceData, ref m_TerrainHeightData, bestSnapPosition.m_Position, out float waterDepth);
                float elevation = m_Elevation;
                if (waterDepth >= 0.2f && (m_PlaceableData.m_PlacementFlags & (Game.Net.PlacementFlags.OnGround | Game.Net.PlacementFlags.Floating)) == Game.Net.PlacementFlags.OnGround)
                {
                    if (m_PlaceableData.m_ElevationRange.max > 0f)
                    {
                        elevation = math.max(m_Elevation, m_PlaceableData.m_MinWaterElevation);
                        bestSnapPosition.m_Elevation = math.max(bestSnapPosition.m_Elevation, m_PlaceableData.m_MinWaterElevation);
                    }
                    else
                    {
                        bestSnapPosition.m_Position.y = TerrainUtils.SampleHeight(ref m_TerrainHeightData, bestSnapPosition.m_Position);
                    }
                }
                bestSnapPosition.m_Position.y += elevation;
            }

            // Copy of the vanilla NetToolSystem.SnapJob.AdjustMiddlePoint: the middle point follows the moved end point.
            private void AdjustMiddlePoint(ref ControlPoint bestSnapPosition)
            {
                NetGeometryData netGeometryData = m_GeometryData;
                float2 float5 = (((netGeometryData.m_Flags & Game.Net.GeometryFlags.SnapCellSize) == 0) ? (netGeometryData.m_DefaultWidth * new float2(16f, 8f)) : ((float)ZoneUtils.GetCellWidth(netGeometryData.m_DefaultWidth) * 8f + new float2(192f, 96f)));
                float2 float6 = float5 * 11f;
                if (m_ControlPoints.Length == 2)
                {
                    ControlPoint controlPoint = m_ControlPoints[m_ControlPoints.Length - 2];
                    float2 value = bestSnapPosition.m_Position.xz - controlPoint.m_Position.xz;
                    if (MathUtils.TryNormalize(ref value))
                    {
                        bestSnapPosition.m_Direction = value;
                    }
                    if (m_Mode == Mode.Grid && math.distance(controlPoint.m_Position.xz, bestSnapPosition.m_Position.xz) > float6.x)
                    {
                        bestSnapPosition.m_Position.xz = controlPoint.m_Position.xz + value * float6.x;
                        bestSnapPosition.m_OriginalEntity = Entity.Null;
                    }
                    return;
                }
                if (m_ControlPoints.Length != 3)
                {
                    return;
                }
                ControlPoint controlPoint2 = m_ControlPoints[m_ControlPoints.Length - 3];
                ControlPoint value2 = m_ControlPoints[m_ControlPoints.Length - 2];
                if (m_Mode == Mode.Grid)
                {
                    float2 x = bestSnapPosition.m_Position.xz - controlPoint2.m_Position.xz;
                    float2 float7 = new float2(math.dot(x, value2.m_Direction), math.dot(x, MathUtils.Right(value2.m_Direction)));
                    bool2 bool5 = math.abs(float7) > float6;
                    float7 = math.select(float7, math.select(float6, -float6, float7 < 0f), bool5);
                    value2.m_Position = controlPoint2.m_Position;
                    value2.m_Position.xz += value2.m_Direction * float7.x;
                    if (math.any(bool5))
                    {
                        bestSnapPosition.m_Position.xz = value2.m_Position.xz + MathUtils.Right(value2.m_Direction) * float7.y;
                        bestSnapPosition.m_OriginalEntity = Entity.Null;
                    }
                }
                else
                {
                    value2.m_Elevation = (controlPoint2.m_Elevation + bestSnapPosition.m_Elevation) * 0.5f;
                    float2 float8 = bestSnapPosition.m_Position.xz - controlPoint2.m_Position.xz;
                    float2 direction = value2.m_Direction;
                    float2 value3 = float8;
                    if (MathUtils.TryNormalize(ref value3))
                    {
                        float num = math.dot(direction, value3);
                        if (num >= 0.70710677f)
                        {
                            float2 float9 = math.lerp(controlPoint2.m_Position.xz, bestSnapPosition.m_Position.xz, 0.5f);
                            Line2 line = new Line2(controlPoint2.m_Position.xz, controlPoint2.m_Position.xz + direction);
                            Line2 line2 = new Line2(float9, float9 + MathUtils.Right(value3));
                            if (MathUtils.Intersect(line, line2, out float2 t))
                            {
                                value2.m_Position = controlPoint2.m_Position;
                                value2.m_Position.xz += direction * t.x;
                                float2 value4 = bestSnapPosition.m_Position.xz - value2.m_Position.xz;
                                if (MathUtils.TryNormalize(ref value4))
                                {
                                    bestSnapPosition.m_Direction = value4;
                                }
                            }
                        }
                        else if (num >= 0f)
                        {
                            float2 float10 = math.lerp(controlPoint2.m_Position.xz, bestSnapPosition.m_Position.xz, 0.5f);
                            Line2 line3 = new Line2(controlPoint2.m_Position.xz, controlPoint2.m_Position.xz + MathUtils.Right(direction));
                            Line2 line4 = new Line2(float10, float10 + MathUtils.Right(value3));
                            if (MathUtils.Intersect(line3, line4, out float2 t2))
                            {
                                value2.m_Position = controlPoint2.m_Position;
                                value2.m_Position.xz += direction * math.abs(t2.x);
                                float2 value5 = bestSnapPosition.m_Position.xz - MathUtils.Position(line3, t2.x);
                                if (MathUtils.TryNormalize(ref value5))
                                {
                                    bestSnapPosition.m_Direction = math.select(MathUtils.Right(value5), MathUtils.Left(value5), math.dot(MathUtils.Right(direction), value3) < 0f);
                                }
                            }
                        }
                        else
                        {
                            value2.m_Position = controlPoint2.m_Position;
                            value2.m_Position.xz += direction * math.abs(math.dot(float8, MathUtils.Right(direction)) * 0.5f);
                            bestSnapPosition.m_Direction = -value2.m_Direction;
                        }
                    }
                    else
                    {
                        value2.m_Position = controlPoint2.m_Position;
                    }
                }
                if (value2.m_Elevation < 0f)
                {
                    value2.m_Position.y = TerrainUtils.SampleHeight(ref m_TerrainHeightData, value2.m_Position) + value2.m_Elevation;
                }
                else
                {
                    value2.m_Position.y = WaterUtils.SampleHeight(ref m_WaterSurfaceData, ref m_TerrainHeightData, value2.m_Position) + value2.m_Elevation;
                }
                m_ControlPoints[m_ControlPoints.Length - 2] = value2;
            }
        }
    }
}
