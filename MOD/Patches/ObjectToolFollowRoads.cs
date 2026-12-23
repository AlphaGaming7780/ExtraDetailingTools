using Colossal.Entities;
using Colossal.Mathematics;
using ExtraDetailingTools.Snapping;
using Game.Common;
using Game.Net;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using HarmonyLib;
using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using AgeMask = Game.Tools.AgeMask;

namespace ExtraDetailingTools.Patches
{
    // Follow Roads: when both ends of a line are snapped on connected roads (SnapFollowRoads), the objects are placed
    // along the side of these roads. The vanilla definitions only know straight lines and simple curves: call them once per piece of the path.
    [HarmonyPatch(typeof(ObjectToolBaseSystem), "CreateDefinitions")]
    class ObjectToolFollowRoadsPatch
    {
        private delegate JobHandle CreateDefinitionsDelegate(ObjectToolBaseSystem instance, Entity objectPrefab, Entity transformPrefab, Entity brushPrefab, Entity owner, Entity original, Entity laneEditor, Entity theme, NativeList<ControlPoint> controlPoints, NativeReference<ObjectToolBaseSystem.AttachmentData> attachmentPrefab, bool editorMode, bool lefthandTraffic, bool removing, bool stamping, float brushSize, float brushAngle, float brushStrength, float distance, float deltaTime, RandomSeed randomSeed, Snap snap, AgeMask ageMask, bool randomizeAge, float age, bool decorationMode, PlacementOverrides overrides, JobHandle inputDeps);

        private static readonly CreateDefinitionsDelegate s_CreateDefinitions = (CreateDefinitionsDelegate)Delegate.CreateDelegate(
            typeof(CreateDefinitionsDelegate), AccessTools.Method(typeof(ObjectToolBaseSystem), "CreateDefinitions"));

        // The calls below go through this patch again.
        private static bool s_Running;

        // Path of the last definitions and the ends it was made for, null when the line follows no road (GuideLinesFollowRoadsPatch).
        private static FollowRoadsPath s_Path;
        private static ControlPoint.SnapSource s_PathStart;
        private static ControlPoint.SnapSource s_PathEnd;

        public static bool TryGetCurrentPath(NativeList<ControlPoint> controlPoints, out FollowRoadsPath path)
        {
            path = s_Path;
            return path != null && controlPoints.Length >= 2
                && IsSame(controlPoints[0].m_SnapSource, s_PathStart)
                && IsSame(controlPoints[controlPoints.Length - 1].m_SnapSource, s_PathEnd);
        }

        private static bool IsSame(ControlPoint.SnapSource a, ControlPoint.SnapSource b)
            => a.m_Entity == b.m_Entity && a.m_CurvePosition == b.m_CurvePosition && a.m_Offset == b.m_Offset;

        public static bool Prefix(ObjectToolBaseSystem __instance, ref JobHandle __result, Entity objectPrefab, Entity transformPrefab, Entity brushPrefab, Entity owner, Entity original, Entity laneEditor, Entity theme, NativeList<ControlPoint> controlPoints, NativeReference<ObjectToolBaseSystem.AttachmentData> attachmentPrefab, bool editorMode, bool lefthandTraffic, bool removing, bool stamping, float brushSize, float brushAngle, float brushStrength, float distance, float deltaTime, RandomSeed randomSeed, Snap snap, AgeMask ageMask, bool randomizeAge, float age, bool decorationMode, PlacementOverrides overrides, JobHandle inputDeps)
        {
            if (s_Running) return true;
            s_Path = null;

            // distance is only set in Line and Curve modes. With an owner, each call would update the owner again.
            if (distance <= 0f || brushPrefab != Entity.Null || owner != Entity.Null || original != Entity.Null
                || __instance is not ObjectToolSystem tool
                || (tool.actualMode != ObjectToolSystem.Mode.Line && tool.actualMode != ObjectToolSystem.Mode.Curve)) return true;

            // The snap job writes the control points.
            inputDeps.Complete();
            if (controlPoints.Length < 2) return true;

            ControlPoint start = controlPoints[0];
            ControlPoint end = controlPoints[controlPoints.Length - 1];
            if (!TryGetPath(__instance, start, end, distance, out FollowRoadsPath path)) return true;
            s_Path = path;
            s_PathStart = start.m_SnapSource;
            s_PathEnd = end.m_SnapSource;

            TerrainHeightData terrainHeightData = __instance.World.GetOrCreateSystemManaged<TerrainSystem>().GetHeightData();
            __instance.EntityManager.TryGetComponent(objectPrefab, out PlaceableObjectData placeableData);
            float2 startDirection = path.GetDirection(0);
            JobHandle result = inputDeps;

            s_Running = true;
            try
            {
                FollowRoadsPath.Chunk chunk;
                for (int first = 0; first < path.Count; first += chunk.Count)
                {
                    chunk = path.GetChunk(first);
                    if (path.IsSkipped(first)) continue;
                    int last = first + chunk.Count - 1;
                    bool elevated = path.IsElevated(first);

                    ControlPoint a = start;
                    a.m_Position = GetPosition(path, first, start, end);
                    a.m_OriginalEntity = Entity.Null;
                    if (elevated)
                    {
                        a.m_Position = path.GetPosition(first);
                        a.m_Position.y += placeableData.m_PlacementOffset.y;
                        a.m_Elevation = math.max(0f, a.m_Position.y - TerrainUtils.SampleHeight(ref terrainHeightData, a.m_Position));
                    }
                    ControlPoint b = a;
                    b.m_Position.xz = chunk.Middle;
                    ControlPoint c = a;
                    c.m_Position = GetPosition(path, last, start, end);

                    RandomSeed chunkSeed = randomSeed;
                    if (first != 0)
                    {
                        // The objects are numbered from 0 in each call: without its own seed, each piece would repeat the same variations.
                        UnsafeUtility.As<RandomSeed, uint>(ref chunkSeed) ^= (uint)first * 0x9E3779B9u;
                        float angle = MathUtils.RotationAngleRight(startDirection, path.GetDirection(first)) + GetRandomAngle(placeableData.m_RotationSymmetry, chunkSeed);
                        a.m_Rotation = math.normalizesafe(math.mul(start.m_Rotation, quaternion.RotateY(angle)), quaternion.identity);
                    }

                    NativeList<ControlPoint> points = new NativeList<ControlPoint>(3, Allocator.TempJob);
                    points.Add(in a);
                    points.Add(in b);
                    points.Add(in c);
                    // Without distance, the game places a single object on the first point and keeps its height.
                    float spacing = elevated ? 0f : chunk.Spacing;

                    JobHandle handle = s_CreateDefinitions(__instance, objectPrefab, transformPrefab, brushPrefab, owner, original, laneEditor, theme, points, attachmentPrefab, editorMode, lefthandTraffic, removing, stamping, brushSize, brushAngle, brushStrength, spacing, deltaTime, chunkSeed, snap, ageMask, randomizeAge, age, decorationMode, overrides, inputDeps);
                    points.Dispose(handle);
                    result = JobHandle.CombineDependencies(result, handle);
                }
            }
            finally
            {
                s_Running = false;
            }

            __result = result;
            return false;
        }

        private static bool TryGetPath(ObjectToolBaseSystem tool, ControlPoint start, ControlPoint end, float distance, out FollowRoadsPath path)
        {
            path = null;
            ControlPoint.SnapSource from = start.m_SnapSource;
            ControlPoint.SnapSource to = end.m_SnapSource;
            if (from.m_Entity == Entity.Null || to.m_Entity == Entity.Null) return false;
            if (from.m_Entity == to.m_Entity && math.abs(from.m_CurvePosition - to.m_CurvePosition) < 0.0001f) return false;

            SnapContext context = SnapContext.CreateRoads(tool);
            ComponentLookup<Temp> tempData = tool.GetComponentLookup<Temp>(true);
            if (!SnapFollowRoads.TryGetRoad(ref context, ref tempData, from.m_Entity, out _, out NetCompositionData startComposition)
                || !SnapFollowRoads.TryGetRoad(ref context, ref tempData, to.m_Entity, out _, out NetCompositionData endComposition)) return false;

            float2 offsets = GetOffsets(from.m_Offset, startComposition, to.m_Offset, endComposition);
            NativeList<FollowRoadsRoute.Step> steps = new NativeList<FollowRoadsRoute.Step>(16, Allocator.Temp);
            bool found = FollowRoadsRoute.Find(ref context, ref tempData, from, to.m_Entity, to.m_CurvePosition, to.m_Offset > 0f ? 1f : -1f, ref steps, out _)
                && FollowRoadsPath.TryCreate(ref context, ref tempData, steps, from, to, offsets, distance, out path);
            steps.Dispose();
            return found;
        }

        // Offsets from the side of the road at both ends: each one keeps the value it was placed with.
        // At the middle of its road, an end may have been limited by the width: the other end tells if the user asked for less.
        // Without that, going from the middle of a wide road to the middle of a narrow one would leave the middle of the wide one.
        private static float2 GetOffsets(float startSideOffset, NetCompositionData startComposition, float endSideOffset, NetCompositionData endComposition)
        {
            const float kTolerance = 0.001f;
            float start = math.abs(startSideOffset) - startComposition.m_Width * 0.5f;
            float end = math.abs(endSideOffset) - endComposition.m_Width * 0.5f;
            bool startLimited = math.abs(startSideOffset) <= SnapFollowRoads.kMinSideOffset + kTolerance;
            bool endLimited = math.abs(endSideOffset) <= SnapFollowRoads.kMinSideOffset + kTolerance;

            float2 offsets = new float2(startLimited ? math.min(start, end) : start, endLimited ? math.min(start, end) : end);
            // Rounding.
            if (math.abs(offsets.x - offsets.y) <= kTolerance) offsets.x = offsets.y;
            return offsets;
        }

        // The height only matters for the objects that don't go on the terrain, the others are sampled by the game.
        private static float3 GetPosition(FollowRoadsPath path, int index, ControlPoint start, ControlPoint end)
        {
            float2 position = path.GetPosition(index).xz;
            float height = math.lerp(start.m_Position.y, end.m_Position.y, (float)index / math.max(1, path.Count - 1));
            return new float3(position.x, height, position.y);
        }

        // Like the vanilla CreateCurve, which skips the first object of each call.
        private static float GetRandomAngle(RotationSymmetry symmetry, RandomSeed seed)
        {
            if (symmetry == RotationSymmetry.None) return 0f;
            Unity.Mathematics.Random random = seed.GetRandom(1000001);
            return symmetry == RotationSymmetry.Any
                ? random.NextFloat(math.PI * 2f)
                : math.PI * 2f * random.NextInt((int)symmetry) / (int)symmetry;
        }
    }
}
