using Colossal.Collections;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace ExtraDetailingTools.Snapping
{
    // Object Surface on nets, Burst compatible:
    // - the top of the nets hit by the raycast (roads, paths, tracks...), NetFences excepted (SnapNetFence),
    // - the side walls of raised nets and the retaining walls of lowered nets (composition pieces moved to the terrain),
//   that the vanilla raycast never hits.
    // m_OriginalEntity stays the net (CalculateHeight / AlignToSurface keep the hit height),
    // the caller must clear it (ClearOriginal) before the definitions so the object isn't attached to the net.
    public static class SnapNetSurface
    {
        // Below this height between the net and the terrain, the side has no visible wall.
        public const float kMinWallHeight = 0.3f;
        // Distance outside the wall where the terrain height is read (the terrain under the net is flattened to it).
        public const float kTerrainSampleOffset = 2f;
        // How far past the raycast hit a retaining wall is still taken.
        public const float kRetainingReach = 6f;
        // How far past the raycast hit the wall test looks at all.
        public const float kFarReach = 100f;

        public static bool IsNet(ref SnapContext context, Entity entity)
        {
            return entity != Entity.Null && (context.m_CurveData.HasComponent(entity) || context.m_ConnectedEdges.HasBuffer(entity));
        }

        public static void ClearOriginal(ref SnapContext context, ref ControlPoint controlPoint)
        {
            if (IsNet(ref context, controlPoint.m_OriginalEntity))
            {
                controlPoint.m_OriginalEntity = Entity.Null;
            }
        }

        // The net raycast leaves no hit direction. With one, the hit is the mesh of an object owned by the net
        // (a pillar...), the object raycast gave its net as owner.
        public static bool IsNetObjectHit(ref SnapContext context, ControlPoint controlPoint)
        {
            return IsNet(ref context, controlPoint.m_OriginalEntity) && !SnapNetFence.IsNetFence(ref context, controlPoint.m_OriginalEntity)
                && math.lengthsq(controlPoint.m_HitDirection) > 0.25f;
        }

        // Surface of an object owned by a net (Objects target), on its hit normal.
        public static void SnapObject(ref SnapContext context, ControlPoint controlPoint, ref ControlPoint bestSnapPosition)
        {
            if (!IsNetObjectHit(ref context, controlPoint)) return;

            ControlPoint snapPosition = controlPoint;
            snapPosition.m_Position = controlPoint.m_HitPosition;
            snapPosition.m_HitDirection = math.normalizesafe(controlPoint.m_HitDirection, math.up());
            snapPosition.m_ElementIndex = new int2(-1, -1);
            snapPosition.m_SnapPriority = ToolUtils.CalculateSnapPriority(0f, 1f, 1f, controlPoint.m_HitPosition, snapPosition.m_Position, snapPosition.m_Direction);
            ToolUtils.AddSnapPosition(ref bestSnapPosition, snapPosition);
        }

        // Top of the hit net, only for the given layers (the vanilla raycast may add other ones).
        public static void SnapTop(ref SnapContext context, ControlPoint controlPoint, Layer layers, ref ControlPoint bestSnapPosition)
        {
            Entity entity = controlPoint.m_OriginalEntity;
            if (!IsNet(ref context, entity) || SnapNetFence.IsNetFence(ref context, entity) || IsNetObjectHit(ref context, controlPoint)) return;
            if (!context.m_PrefabRefData.TryGetComponent(entity, out PrefabRef prefabRef)
                || !context.m_PrefabNetData.TryGetComponent(prefabRef.m_Prefab, out NetData netData)
                || (netData.m_RequiredLayers & layers) == 0) return;

            ControlPoint snapPosition = controlPoint;
            snapPosition.m_Position = controlPoint.m_HitPosition;
            snapPosition.m_HitDirection = math.up();
            snapPosition.m_ElementIndex = new int2(-1, -1);
            if (context.m_CurveData.TryGetComponent(entity, out Curve curve))
            {
                MathUtils.Distance(curve.m_Bezier.xz, controlPoint.m_HitPosition.xz, out float t);
                snapPosition.m_CurvePosition = t;
                snapPosition.m_Direction = math.normalizesafe(MathUtils.Tangent(curve.m_Bezier, t).xz, new float2(0f, 1f));
            }
            snapPosition.m_SnapPriority = ToolUtils.CalculateSnapPriority(0f, 1f, 1f, controlPoint.m_HitPosition, snapPosition.m_Position, snapPosition.m_Direction);
            ToolUtils.AddSnapPosition(ref bestSnapPosition, snapPosition);
        }

        // Side wall of a raised net (lowered to the terrain) or of a lowered net (retaining wall, raised to the terrain)
        // crossed by the view ray (camera to raycast hit) before the raycast hit.
        // Higher priority than the other surface snaps: the wall is in front of what the raycast hit.
        public static void SnapWall(ref SnapContext context, NativeQuadTree<Entity, QuadTreeBoundsXZ> netSearchTree, float3 viewOrigin, ControlPoint controlPoint, bool walls, Layer floorLayers, ref ControlPoint bestSnapPosition)
        {
            Line3.Segment line = new Line3.Segment(viewOrigin, controlPoint.m_HitPosition);
            float length = MathUtils.Length(line);
            if (length < 0.01f) return;
            // The ray goes on past the raycast hit (MathUtils.Intersect only finds crossings inside the segment).
            float extendedLength = length + kFarReach;
            Line3.Segment extended = new Line3.Segment(viewOrigin, viewOrigin + (controlPoint.m_HitPosition - viewOrigin) * (extendedLength / length));

            WallIterator iterator = new WallIterator
            {
                m_Line = extended,
                m_Hit = controlPoint.m_HitPosition,
                // A bit past the raycast hit: it can be right on the wall foot.
                m_MaxT = (length + 0.5f) / extendedLength,
                // Retaining wall: the terrain height map slopes down in front of the wall face (coarse cells), so the
                // raycast hits the terrain before the wall, the higher on the wall the earlier.
                m_MaxTRetaining = (length + kRetainingReach) / extendedLength,
                // The terrain height map is not lowered under a lowered road (the terrain is only clipped there): a
                // terrain hit inside the trench is not a real surface, the ray goes on down to the walls.
                m_HitIsTerrain = context.m_TerrainEntityData.HasComponent(controlPoint.m_OriginalEntity),
                m_BestT = float.MaxValue,
                m_EdgeGeometryData = context.m_EdgeGeometryData,
                m_CompositionData = context.m_CompositionData,
                m_StartNodeGeometryData = context.m_StartNodeGeometryData,
                m_EndNodeGeometryData = context.m_EndNodeGeometryData,
                m_PrefabCompositionData = context.m_PrefabCompositionData,
                m_PrefabCompositionPieces = context.m_PrefabCompositionPieces,
                m_TerrainHeightData = context.m_TerrainHeightData,
                m_CurveData = context.m_CurveData,
                m_PrefabRefData = context.m_PrefabRefData,
                m_PrefabNetData = context.m_PrefabNetData,
                m_Walls = walls,
                m_FloorLayers = floorLayers,
            };
            netSearchTree.Iterate(ref iterator);
            if (iterator.m_BestEdge == Entity.Null) return;

            if (iterator.m_BestIsFloor)
            {
                // Road at the bottom of a trench, under the terrain hit: same as SnapTop.
                ControlPoint floorPosition = controlPoint;
                floorPosition.m_OriginalEntity = iterator.m_BestEdge;
                floorPosition.m_ElementIndex = new int2(-1, -1);
                floorPosition.m_Position = iterator.m_BestPosition;
                floorPosition.m_HitPosition = iterator.m_BestPosition;
                floorPosition.m_HitDirection = math.up();
                floorPosition.m_CurvePosition = iterator.m_BestCurveT;
                floorPosition.m_Direction = math.normalizesafe(iterator.m_BestTangent.xz, new float2(0f, 1f));
                floorPosition.m_SnapPriority = ToolUtils.CalculateSnapPriority(1f, 1f, 1f, iterator.m_BestPosition, floorPosition.m_Position, floorPosition.m_Direction);
                ToolUtils.AddSnapPosition(ref bestSnapPosition, floorPosition);
                return;
            }

            float3 tangent = iterator.m_BestTangent;
            float3 normal = math.normalizesafe(new float3(tangent.z, 0f, -tangent.x), new float3(0f, 0f, 1f));
            if (math.dot(normal.xz, line.a.xz - iterator.m_BestPosition.xz) < 0f) normal = -normal;

            ControlPoint snapPosition = controlPoint;
            snapPosition.m_OriginalEntity = iterator.m_BestEdge;
            snapPosition.m_ElementIndex = new int2(-1, -1);
            snapPosition.m_Position = iterator.m_BestPosition;
            snapPosition.m_HitPosition = iterator.m_BestPosition;
            snapPosition.m_HitDirection = normal;
            snapPosition.m_Direction = math.normalizesafe(tangent.xz, new float2(0f, 1f));
            snapPosition.m_SnapPriority = ToolUtils.CalculateSnapPriority(1f, 1f, 1f, iterator.m_BestPosition, snapPosition.m_Position, snapPosition.m_Direction);
            ToolUtils.AddSnapPosition(ref bestSnapPosition, snapPosition);
        }

        private struct WallIterator : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Line3.Segment m_Line;
            public float m_MaxT;
            public float m_MaxTRetaining;
            public float3 m_Hit;
            public bool m_HitIsTerrain;
            public ComponentLookup<EdgeGeometry> m_EdgeGeometryData;
            public ComponentLookup<Composition> m_CompositionData;
            public ComponentLookup<StartNodeGeometry> m_StartNodeGeometryData;
            public ComponentLookup<EndNodeGeometry> m_EndNodeGeometryData;
            public ComponentLookup<NetCompositionData> m_PrefabCompositionData;
            public BufferLookup<NetCompositionPiece> m_PrefabCompositionPieces;
            public TerrainHeightData m_TerrainHeightData;
            public ComponentLookup<Curve> m_CurveData;
            public ComponentLookup<PrefabRef> m_PrefabRefData;
            public ComponentLookup<NetData> m_PrefabNetData;
            public bool m_Walls;
            public Layer m_FloorLayers;

            public bool m_BestIsFloor;
            public float m_BestCurveT;
            public float m_BestT;
            public float3 m_BestPosition;
            public float3 m_BestTangent;
            public Entity m_BestEdge;


            public bool Intersect(QuadTreeBoundsXZ bounds)
            {
                return MathUtils.Intersect(bounds.m_Bounds.xz, m_Line.xz, out float2 _);
            }

            public void Iterate(QuadTreeBoundsXZ bounds, Entity item)
            {
                if (!MathUtils.Intersect(bounds.m_Bounds.xz, m_Line.xz, out float2 _)) return;
                if (!m_CompositionData.TryGetComponent(item, out Composition composition)) return;

                // Edge: both sides of its two segments.
                if (m_EdgeGeometryData.TryGetComponent(item, out EdgeGeometry geometry) && GetWalls(composition.m_Edge, out Walls walls))
                {
                    if (m_Walls)
                    {
                        for (int side = 0; side < 2; side++)
                        {
                            CheckStrip(walls, geometry.m_Start.m_Left, geometry.m_Start.m_Right, 0f, 1f, side, item);
                            CheckStrip(walls, geometry.m_End.m_Left, geometry.m_End.m_Right, 0f, 1f, side, item);
                        }
                    }
                    if (walls.m_Lowered && m_HitIsTerrain) CheckFloor(item, walls.m_Trench);
                }

                // Node parts of the edge (bends, dead ends, intersections): left half and right half.
                if (!m_Walls) return;
                if (m_StartNodeGeometryData.TryGetComponent(item, out StartNodeGeometry startNode) && GetWalls(composition.m_StartNode, out Walls startWalls))
                {
                    CheckNode(startWalls, startNode.m_Geometry, item);
                }
                if (m_EndNodeGeometryData.TryGetComponent(item, out EndNodeGeometry endNode) && GetWalls(composition.m_EndNode, out Walls endWalls))
                {
                    CheckNode(endWalls, endNode.m_Geometry, item);
                }
            }

            private void CheckNode(Walls walls, EdgeNodeGeometry geometry, Entity item)
            {
                if (geometry.m_MiddleRadius > 0f)
                {
                    // Round end (dead end, cul-de-sac): the two halves of the turn each span the full width.
                    for (int side = 0; side < 2; side++)
                    {
                        CheckStrip(walls, geometry.m_Left.m_Left, geometry.m_Left.m_Right, 0f, 1f, side, item);
                        CheckStrip(walls, geometry.m_Right.m_Left, geometry.m_Right.m_Right, 0f, 1f, side, item);
                    }
                    return;
                }
                CheckStrip(walls, geometry.m_Left.m_Left, geometry.m_Left.m_Right, 0f, 0.5f, 0, item);
                CheckStrip(walls, geometry.m_Right.m_Left, geometry.m_Right.m_Right, 0.5f, 1f, 1, item);
            }

            private struct Walls
            {
                public bool m_Raised;
                public bool m_Lowered;
                public float m_Width;
                public float m_Trench;      // Width between the two retaining walls.
                public bool2 m_HasRaised;
                public float2 m_RaisedU;
                public bool2 m_HasLowered;
                public float2 m_LoweredU;
            }

            // Wall faces: inner side of the outermost side piece lowered to the terrain (Raised Side Piece: the deck
            // overhangs its wall; Lowered Side Piece: the retaining wall, its face is on the net side).
            private bool GetWalls(Entity composition, out Walls walls)
            {
                walls = default;
                if (!m_PrefabCompositionData.TryGetComponent(composition, out NetCompositionData compositionData)
                    || !m_PrefabCompositionPieces.TryGetBuffer(composition, out DynamicBuffer<NetCompositionPiece> pieces)) return false;
                CompositionFlags.Side sides = compositionData.m_Flags.m_Left | compositionData.m_Flags.m_Right;
                walls.m_Raised = (sides & CompositionFlags.Side.Raised) != 0;
                walls.m_Lowered = (sides & CompositionFlags.Side.Lowered) != 0;
                walls.m_Width = compositionData.m_Width;
                if ((!walls.m_Raised && !walls.m_Lowered) || walls.m_Width < 0.01f) return false;
                for (int side = 0; side < 2; side++)
                {
                    float raisedU = 0f, loweredU = 0f;
                    walls.m_HasRaised[side] = walls.m_Raised && FaceU(pieces, walls.m_Width, side, false, out raisedU);
                    walls.m_RaisedU[side] = raisedU;
                    walls.m_HasLowered[side] = walls.m_Lowered && FaceU(pieces, walls.m_Width, side, true, out loweredU);
                    walls.m_LoweredU[side] = loweredU;
                }
                walls.m_Trench = math.all(walls.m_HasLowered) ? (walls.m_LoweredU.y - walls.m_LoweredU.x) * walls.m_Width : walls.m_Width;
                return true;
            }

            // One side of a strip between two curves, at u0 and u1 of the composition width (0 left, 1 right).
            // Inverted edges can swap the composition sides: the terrain outside decides
            // (raised wall: terrain under the net, retaining wall: terrain over it).
            private void CheckStrip(Walls walls, Bezier4x3 curve0, Bezier4x3 curve1, float u0, float u1, int side, Entity item)
            {
                float outside = kTerrainSampleOffset / walls.m_Width;
                float outsideU = side == 0 ? -outside : 1f + outside;
                float span = u1 - u0;
                if (walls.m_HasRaised[side])
                {
                    CheckCurve(Lerp(curve0, curve1, (walls.m_RaisedU[side] - u0) / span), Lerp(curve0, curve1, (outsideU - u0) / span), false, 0f, item);
                }
                if (walls.m_HasLowered[side])
                {
                    CheckCurve(Lerp(curve0, curve1, (walls.m_LoweredU[side] - u0) / span), Lerp(curve0, curve1, (outsideU - u0) / span), true, walls.m_Trench, item);
                }
            }

            // The terrain height map is not lowered under a lowered road: a terrain hit over the trench hides its road.
            private void CheckFloor(Entity edge, float trench)
            {
                if (m_FloorLayers == Layer.None
                    || !m_PrefabRefData.TryGetComponent(edge, out PrefabRef prefabRef)
                    || !m_PrefabNetData.TryGetComponent(prefabRef.m_Prefab, out NetData netData)
                    || (netData.m_RequiredLayers & m_FloorLayers) == 0
                    || !m_CurveData.TryGetComponent(edge, out Curve curve)) return;

                float3 direction = m_Line.b - m_Line.a;
                if (direction.y > -0.001f) return;
                // Ray point at the road height (twice: the road height changes along the curve).
                float3 position = m_Hit;
                float curveT = 0f;
                float t = 0f;
                for (int i = 0; i < 2; i++)
                {
                    MathUtils.Distance(curve.m_Bezier.xz, position.xz, out curveT);
                    float roadY = MathUtils.Position(curve.m_Bezier, curveT).y;
                    t = (roadY - m_Line.a.y) / direction.y;
                    if (t <= 0f || t > 1f) return;
                    position = MathUtils.Position(m_Line, t);
                }
                float3 center = MathUtils.Position(curve.m_Bezier, curveT);
                if (math.distance(center.xz, position.xz) > trench * 0.5f) return;
                // The ray must reach the road from over the trench, not through the terrain beside it.
                MathUtils.Distance(curve.m_Bezier.xz, m_Hit.xz, out float hitCurveT);
                if (math.distance(MathUtils.Position(curve.m_Bezier, hitCurveT).xz, m_Hit.xz) > trench * 0.5f) return;
                if (t >= m_BestT) return;

                m_BestT = t;
                m_BestPosition = new float3(position.x, center.y, position.z);
                m_BestTangent = MathUtils.Tangent(curve.m_Bezier, curveT);
                m_BestCurveT = curveT;
                m_BestEdge = edge;
                m_BestIsFloor = true;
            }

            // Inner side of the outermost side piece of a side (0 left, 1 right), as u (0 left curves, 1 right curves).
            private static bool FaceU(DynamicBuffer<NetCompositionPiece> pieces, float width, int side, bool retaining, out float u)
            {
                u = 0f;
                float best = 0f;
                bool found = false;
                for (int i = 0; i < pieces.Length; i++)
                {
                    NetCompositionPiece piece = pieces[i];
                    if ((piece.m_PieceFlags & (NetPieceFlags.Side | NetPieceFlags.LowerBottomToTerrain)) != (NetPieceFlags.Side | NetPieceFlags.LowerBottomToTerrain)) continue;
                    if (((piece.m_PieceFlags & NetPieceFlags.RaiseTopToTerrain) != 0) != retaining) continue;
                    float x = side == 0 ? -piece.m_Offset.x : piece.m_Offset.x;
                    if (x <= 0f || (found && x <= best)) continue;
                    best = x;
                    found = true;
                    float inner = x - piece.m_Size.x * 0.5f;
                    u = side == 0 ? 0.5f - inner / width : 0.5f + inner / width;
                }
                return found;
            }

            private static Bezier4x3 Lerp(Bezier4x3 left, Bezier4x3 right, float u)
            {
                return new Bezier4x3(math.lerp(left.a, right.a, u), math.lerp(left.b, right.b, u), math.lerp(left.c, right.c, u), math.lerp(left.d, right.d, u));
            }

            // A curve can be crossed more than once by the ray (round ends, tight bends: the near face and the far
            // one), MathUtils.Intersect gives a single crossing: the curve is tested in parts.
            private void CheckCurve(Bezier4x3 curve, Bezier4x3 terrainCurve, bool raiseTop, float trench, Entity edge)
            {
                const int kParts = 4;
                for (int i = 0; i < kParts; i++)
                {
                    float2 range = new float2(i, i + 1) / kParts;
                    CheckCurvePart(MathUtils.Cut(curve, range), MathUtils.Cut(terrainCurve, range), raiseTop, trench, edge);
                }
            }

            private void CheckCurvePart(Bezier4x3 curve, Bezier4x3 terrainCurve, bool raiseTop, float trench, Entity edge)
            {
                if (!MathUtils.Intersect(curve.xz, m_Line.xz, out float2 t, 8)) return;

                float3 hit = MathUtils.Position(m_Line, t.y);
                float3 curvePosition = MathUtils.Position(curve, t.x);
                float3 outsidePosition = MathUtils.Position(terrainCurve, t.x);
                float terrain = TerrainUtils.SampleHeight(ref m_TerrainHeightData, outsidePosition);
                // The face is seen from outside for a raised wall, from the net for a retaining wall.
                bool cameraOutside = math.dot(m_Line.a.xz - curvePosition.xz, outsidePosition.xz - curvePosition.xz) > 0f;

                // Raised: from the terrain up to the deck (the side piece is over it, its outside is the net edge).
                // Lowered: from the net up to the terrain (over the net).
                float wallBottom = raiseTop ? curvePosition.y : terrain;
                float wallTop = raiseTop ? terrain : curvePosition.y;
                if (wallTop - wallBottom < kMinWallHeight) return;
                float maxT = m_MaxT;
                if (raiseTop)
                {
                    maxT = m_MaxTRetaining;
                    // Terrain hit over this trench (between its walls): the ray goes on.
                    float2 outward = math.normalizesafe(outsidePosition.xz - curvePosition.xz);
                    float hitDepth = math.dot(m_Hit.xz - curvePosition.xz, outward);
                    if (m_HitIsTerrain && hitDepth < 0f && hitDepth > -trench - 0.5f) maxT = 1f;
                }
                if (t.y > maxT || t.y >= m_BestT || cameraOutside == raiseTop || hit.y > wallTop || hit.y < wallBottom) return;

                m_BestIsFloor = false;

                m_BestT = t.y;
                m_BestPosition = new float3(curvePosition.x, hit.y, curvePosition.z);
                m_BestTangent = MathUtils.Tangent(curve, t.x);
                m_BestEdge = edge;
            }
        }
    }
}
