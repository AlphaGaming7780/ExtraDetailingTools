using Colossal.Mathematics;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace ExtraDetailingTools.Snapping
{
    // Shortest way between two points of the road network, following one side of the roads. Burst compatible.
    public static class FollowRoadsRoute
    {
        // A road of the route, forward when it is followed from its start to its end.
        public struct Step
        {
            public Entity m_Edge;
            public bool m_Forward;

            public float Sign => m_Forward ? 1f : -1f;
        }

        private struct Visit
        {
            public Step m_Step;
            public int m_Parent;
            public float m_Length;      // From the start of the line to the end of this road.
            public bool m_Done;
        }

        private const float kMaxLength = 1500f;
        private const int kMaxVisits = 256;
        // What can't have objects across it at an intersection.
        private const Layer kBlockingLayers = Layer.Road | Layer.PublicTransportRoad | Layer.TrainTrack | Layer.TramTrack | Layer.SubwayTrack;

        // start.m_Offset gives the side to follow. requiredSide: side of the last road (1 left, -1 right), 0 for the one the shortest route reaches.
        public static bool Find(ref SnapContext context, ref ComponentLookup<Temp> tempData, ControlPoint.SnapSource start, Entity endEdge, float endPosition,
            float requiredSide, ref NativeList<Step> steps, out float endSide)
        {
            steps.Clear();
            float startSide = start.m_Offset > 0f ? 1f : -1f;
            endSide = startSide;

            if (start.m_Entity == endEdge)
            {
                if (requiredSide != 0f && requiredSide != startSide) return false;
                steps.Add(new Step { m_Edge = endEdge, m_Forward = endPosition >= start.m_CurvePosition });
                return true;
            }

            if (!context.m_CurveData.TryGetComponent(start.m_Entity, out Curve startCurve)
                || !context.m_CurveData.TryGetComponent(endEdge, out Curve endCurve)) return false;

            NativeList<Visit> visits = new NativeList<Visit>(64, Allocator.Temp);
            // m_CurvePosition goes from 0 to 2.
            float startFraction = start.m_CurvePosition * 0.5f;
            visits.Add(new Visit { m_Step = new Step { m_Edge = start.m_Entity, m_Forward = true }, m_Parent = -1, m_Length = startCurve.m_Length * (1f - startFraction) });
            visits.Add(new Visit { m_Step = new Step { m_Edge = start.m_Entity, m_Forward = false }, m_Parent = -1, m_Length = startCurve.m_Length * startFraction });

            float bestLength = kMaxLength;
            int bestParent = -1;
            Step bestStep = default;

            while (true)
            {
                int current = -1;
                float length = bestLength;
                for (int i = 0; i < visits.Length; i++)
                {
                    if (visits[i].m_Done || visits[i].m_Length >= length) continue;
                    current = i;
                    length = visits[i].m_Length;
                }
                if (current == -1) break;

                Visit visit = visits[current];
                visit.m_Done = true;
                visits[current] = visit;

                // Side of the roads for someone going along the route: it never changes.
                float routeSide = startSide * GetFirst(visits, current).Sign;
                if (!TryGetExit(ref context, visit.m_Step, out Entity node)
                    || !context.m_ConnectedEdges.TryGetBuffer(node, out DynamicBuffer<ConnectedEdge> connectedEdges)) continue;

                for (int i = 0; i < connectedEdges.Length; i++)
                {
                    Entity edge = connectedEdges[i].m_Edge;
                    if (edge == visit.m_Step.m_Edge || !TryGetForward(ref context, edge, node, out bool forward)) continue;
                    Step step = new Step { m_Edge = edge, m_Forward = forward };

                    if (edge == endEdge && (requiredSide == 0f || requiredSide == routeSide * step.Sign))
                    {
                        float fraction = endPosition * 0.5f;
                        float endLength = length + endCurve.m_Length * (forward ? fraction : 1f - fraction);
                        if (endLength < bestLength)
                        {
                            bestLength = endLength;
                            bestParent = current;
                            bestStep = step;
                        }
                    }

                    if (visits.Length >= kMaxVisits
                        || !context.m_CurveData.TryGetComponent(edge, out Curve curve)
                        || !SnapFollowRoads.TryGetRoad(ref context, ref tempData, edge, out _, out _)) continue;

                    float newLength = length + curve.m_Length;
                    if (newLength < bestLength && !IsVisited(visits, step, newLength))
                    {
                        visits.Add(new Visit { m_Step = step, m_Parent = current, m_Length = newLength });
                    }
                }
            }

            bool found = bestParent != -1;
            if (found)
            {
                endSide = startSide * GetFirst(visits, bestParent).Sign * bestStep.Sign;
                steps.Add(bestStep);
                for (int i = bestParent; i != -1; i = visits[i].m_Parent) steps.Add(visits[i].m_Step);
                for (int i = 0; i < steps.Length / 2; i++)
                {
                    Step step = steps[i];
                    steps[i] = steps[steps.Length - 1 - i];
                    steps[steps.Length - 1 - i] = step;
                }
            }
            visits.Dispose();
            return found;
        }

        // Whether another road starts between the two, on the followed side: the line would cross it.
        // routeSide: 1 when the line is on the left of the route, -1 on the right.
        public static bool IsCrossing(ref SnapContext context, Step from, Step to, float routeSide)
        {
            if (!TryGetExit(ref context, from, out Entity node)
                || !context.m_ConnectedEdges.TryGetBuffer(node, out DynamicBuffer<ConnectedEdge> connectedEdges)
                || !TryGetAngle(ref context, from.m_Edge, node, out float fromAngle)
                || !TryGetAngle(ref context, to.m_Edge, node, out float toAngle)) return false;

            float turn = GetTurn(fromAngle, toAngle, routeSide);
            for (int i = 0; i < connectedEdges.Length; i++)
            {
                Entity edge = connectedEdges[i].m_Edge;
                if (edge == from.m_Edge || edge == to.m_Edge
                    || !context.m_PrefabRefData.TryGetComponent(edge, out PrefabRef prefabRef)
                    || !context.m_PrefabNetData.TryGetComponent(prefabRef.m_Prefab, out NetData netData)
                    || (netData.m_RequiredLayers & kBlockingLayers) == Layer.None
                    || !TryGetAngle(ref context, edge, node, out float angle)) continue;
                if (GetTurn(fromAngle, angle, routeSide) < turn) return true;
            }
            return false;
        }

        // From the road the route comes from, the roads on its left are met clockwise.
        private static float GetTurn(float from, float to, float routeSide)
        {
            float turn = (from - to) * routeSide;
            return turn < 0f ? turn + math.PI * 2f : turn;
        }

        // Heading of a road leaving the node.
        private static bool TryGetAngle(ref SnapContext context, Entity edge, Entity node, out float angle)
        {
            angle = 0f;
            if (!TryGetForward(ref context, edge, node, out bool forward) || !context.m_CurveData.TryGetComponent(edge, out Curve curve)) return false;
            float2 direction = forward ? MathUtils.StartTangent(curve.m_Bezier).xz : -MathUtils.EndTangent(curve.m_Bezier).xz;
            angle = math.atan2(direction.y, direction.x);
            return true;
        }

        private static bool TryGetExit(ref SnapContext context, Step step, out Entity node)
        {
            node = Entity.Null;
            if (!context.m_EdgeData.TryGetComponent(step.m_Edge, out Edge edge)) return false;
            node = step.m_Forward ? edge.m_End : edge.m_Start;
            return true;
        }

        // False for the roads that only touch the node by their middle.
        private static bool TryGetForward(ref SnapContext context, Entity edge, Entity node, out bool forward)
        {
            forward = false;
            if (!context.m_EdgeData.TryGetComponent(edge, out Edge edgeData)) return false;
            forward = edgeData.m_Start == node;
            return forward || edgeData.m_End == node;
        }

        private static Step GetFirst(NativeList<Visit> visits, int index)
        {
            while (visits[index].m_Parent != -1) index = visits[index].m_Parent;
            return visits[index].m_Step;
        }

        private static bool IsVisited(NativeList<Visit> visits, Step step, float length)
        {
            for (int i = 0; i < visits.Length; i++)
            {
                Visit visit = visits[i];
                if (visit.m_Step.m_Edge == step.m_Edge && visit.m_Step.m_Forward == step.m_Forward && visit.m_Length <= length) return true;
            }
            return false;
        }
    }
}
