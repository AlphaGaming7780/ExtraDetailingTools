using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace ExtraDetailingTools.Snapping
{
    // NetFence nets (1.6.5+): the vanilla raycast hits a vertical plane on the fence axis (RaycastJobs.RequireHeightCheck),
    // without normal. Gives the snap point on its side (normal towards the viewer) or on its top. Burst compatible.
    public static class SnapNetFence
    {
        // Hits closer than this to the top of the fence go on the top.
        public const float kTopSnapDistance = 0.5f;

        public static bool IsNetFence(ref SnapContext context, Entity entity)
        {
            return context.m_PrefabRefData.TryGetComponent(entity, out PrefabRef prefabRef)
                && context.m_PrefabNetData.TryGetComponent(prefabRef.m_Prefab, out NetData netData)
                && (netData.m_RequiredLayers & Layer.NetFence) != 0;
        }

        // Candidate competing like SnapSurface. m_OriginalEntity stays the fence (CalculateHeight / AlignToSurface keep the hit height),
        // the caller must clear it (ClearOriginal) before the definitions so the object isn't attached to the net.
        public static void Snap(ref SnapContext context, ControlPoint controlPoint, float3 viewOrigin, ref ControlPoint bestSnapPosition)
        {
            if (!IsNetFence(ref context, controlPoint.m_OriginalEntity)) return;
            if (!TryGetAxis(ref context, controlPoint.m_OriginalEntity, controlPoint.m_HitPosition, out Bezier4x3 curve, out float t, out Entity edge)) return;
            if (!context.m_CompositionData.TryGetComponent(edge, out Composition composition)
                || !context.m_PrefabCompositionData.TryGetComponent(composition.m_Edge, out NetCompositionData compositionData)) return;

            float3 axisPoint = MathUtils.Position(curve, t);
            float3 tangent = MathUtils.Tangent(curve, t);
            float3 hit = controlPoint.m_HitPosition;
            float top = axisPoint.y + compositionData.m_HeightRange.max;

            ControlPoint snapPosition = controlPoint;
            snapPosition.m_CurvePosition = t;
            snapPosition.m_Direction = math.normalizesafe(tangent.xz, new float2(0f, 1f));

            if (top - hit.y <= kTopSnapDistance)
            {
                // On the top, centered on the fence axis.
                snapPosition.m_Position = new float3(axisPoint.x, top, axisPoint.z);
                snapPosition.m_HitDirection = math.up();
            }
            else
            {
                // On the side facing the viewer.
                float3 side = math.normalizesafe(new float3(tangent.z, 0f, -tangent.x), new float3(0f, 0f, 1f));
                if (math.dot(side.xz, viewOrigin.xz - hit.xz) < 0f) side = -side;
                snapPosition.m_Position = hit;
                snapPosition.m_HitDirection = side;
            }
            snapPosition.m_HitPosition = snapPosition.m_Position;
            snapPosition.m_SnapPriority = ToolUtils.CalculateSnapPriority(0f, 1f, 1f, hit, snapPosition.m_Position, snapPosition.m_Direction);
            ToolUtils.AddSnapPosition(ref bestSnapPosition, snapPosition);
        }

        public static void ClearOriginal(ref SnapContext context, ref ControlPoint controlPoint)
        {
            if (IsNetFence(ref context, controlPoint.m_OriginalEntity))
            {
                controlPoint.m_OriginalEntity = Entity.Null;
            }
        }

        // Hit on an edge, or on a node (closest connected NetFence edge).
        private static bool TryGetAxis(ref SnapContext context, Entity entity, float3 hit, out Bezier4x3 curve, out float t, out Entity edge)
        {
            curve = default;
            t = 0f;
            edge = Entity.Null;

            if (context.m_CurveData.TryGetComponent(entity, out Curve entityCurve))
            {
                curve = entityCurve.m_Bezier;
                edge = entity;
                MathUtils.Distance(curve.xz, hit.xz, out t);
                return true;
            }

            if (!context.m_ConnectedEdges.TryGetBuffer(entity, out DynamicBuffer<ConnectedEdge> connectedEdges)) return false;

            float bestDistance = float.MaxValue;
            for (int i = 0; i < connectedEdges.Length; i++)
            {
                Entity connected = connectedEdges[i].m_Edge;
                if (!IsNetFence(ref context, connected) || !context.m_CurveData.TryGetComponent(connected, out Curve connectedCurve)) continue;

                float distance = MathUtils.Distance(connectedCurve.m_Bezier.xz, hit.xz, out float connectedT);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    curve = connectedCurve.m_Bezier;
                    t = connectedT;
                    edge = connected;
                }
            }
            return edge != Entity.Null;
        }
    }
}
