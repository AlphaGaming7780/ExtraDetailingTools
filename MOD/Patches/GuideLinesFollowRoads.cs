using ExtraDetailingTools.Snapping;
using Game.Common;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using HarmonyLib;
using System;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

#if RELEASE
using Unity.Burst;
#endif

namespace ExtraDetailingTools.Patches
{
    // Follow Roads: draws the line of the object tool along the roads (ObjectToolFollowRoadsPatch) instead of straight between the points.
    // The vanilla job only gets the first point, so it draws nothing else than its circle, the rest is drawn here.
    [HarmonyPatch(typeof(GuideLinesSystem), "OnUpdate")]
    class GuideLinesFollowRoadsPatch
    {
        private static readonly AccessTools.FieldRef<ObjectToolSystem, NativeList<ControlPoint>> s_ControlPoints = AccessTools.FieldRefAccess<ObjectToolSystem, NativeList<ControlPoint>>("m_ControlPoints");
        private static readonly AccessTools.FieldRef<GuideLinesSystem, NativeList<GuideLinesSystem.TooltipInfo>> s_Tooltips = AccessTools.FieldRefAccess<GuideLinesSystem, NativeList<GuideLinesSystem.TooltipInfo>>("m_Tooltips");
        private static readonly AccessTools.FieldRef<GuideLinesSystem, JobHandle> s_TooltipDeps = AccessTools.FieldRefAccess<GuideLinesSystem, JobHandle>("m_TooltipDeps");
        private static readonly AccessTools.FieldRef<GuideLinesSystem, EntityQuery> s_SettingsQuery = AccessTools.FieldRefAccess<GuideLinesSystem, EntityQuery>("m_RenderingSettingsQuery");

        private static JobHandle s_JobHandle;

        // What Prefix leaves to Finalizer, Path is null when the vanilla line is kept.
        public struct State
        {
            public FollowRoadsPath Path;
            public ObjectToolSystem Tool;
            public NativeList<ControlPoint> ControlPoints;
            public NativeList<ControlPoint> FirstPoint;
            public float3 End;
        }

        public static void Prefix(GuideLinesSystem __instance, out State __state)
        {
            __state = default;
            // The system doesn't know our job, and clears the tooltips it writes.
            s_JobHandle.Complete();

            World world = __instance.World;
            if (world.GetOrCreateSystemManaged<ToolSystem>().activeTool is not ObjectToolSystem tool
                || (tool.actualMode != ObjectToolSystem.Mode.Line && tool.actualMode != ObjectToolSystem.Mode.Curve)
                || tool.state == ObjectToolSystem.State.Adding || tool.state == ObjectToolSystem.State.Removing
                || (world.GetOrCreateSystemManaged<ToolRaycastSystem>().raycastFlags & (RaycastFlags.DebugDisable | RaycastFlags.UIDisable)) != 0) return;

            NativeList<ControlPoint> controlPoints = tool.GetControlPoints(out JobHandle dependencies);
            dependencies.Complete();
            if (!ObjectToolFollowRoadsPatch.TryGetCurrentPath(controlPoints, out FollowRoadsPath path)) return;

            NativeList<ControlPoint> firstPoint = new NativeList<ControlPoint>(1, Allocator.TempJob);
            ControlPoint start = controlPoints[0];
            firstPoint.Add(in start);
            __state = new State
            {
                Path = path,
                Tool = tool,
                ControlPoints = controlPoints,
                FirstPoint = firstPoint,
                End = controlPoints[controlPoints.Length - 1].m_Position,
            };
            s_ControlPoints(tool) = firstPoint;
        }

        // Not a postfix: the tool must get its points back even if the update fails.
        public static void Finalizer(GuideLinesSystem __instance, State __state, Exception __exception)
        {
            if (__state.Path == null) return;
            s_ControlPoints(__state.Tool) = __state.ControlPoints;

            ref JobHandle tooltipDeps = ref s_TooltipDeps(__instance);
            if (__exception != null)
            {
                tooltipDeps.Complete();
                __state.FirstPoint.Dispose();
                return;
            }
            __state.FirstPoint.Dispose(tooltipDeps);

            NativeList<FollowRoadsPath.GuideCurve> curves = new NativeList<FollowRoadsPath.GuideCurve>(64, Allocator.TempJob);
            __state.Path.GetGuide(curves);

            // Same dashes as the vanilla DrawControlPointLine, thin ones where there is no object.
            float width = __state.Tool.distanceScale * 0.125f;
            TerrainHeightData terrainHeightData = __instance.World.GetOrCreateSystemManaged<TerrainSystem>().GetHeightData();
            NativeList<FollowRoadsPath.GuideCurve> dashes = new NativeList<FollowRoadsPath.GuideCurve>(64, Allocator.TempJob);
            __state.Path.GetDashes(dashes, ref terrainHeightData, width * 4f, width * 5f, width * 3f, width * 4f);

            OverlayRenderSystem overlayRenderSystem = __instance.World.GetOrCreateSystemManaged<OverlayRenderSystem>();
            GuideLineSettingsData settings = s_SettingsQuery(__instance).GetSingleton<GuideLineSettingsData>();
            JobHandle jobHandle = IJobExtensions.Schedule(new DrawJob
            {
                m_Curves = curves,
                m_Dashes = dashes,
                m_End = __state.End,
                m_Middle = __state.Path.Middle,
                m_Length = __state.Path.Length,
                m_Width = width,
                m_LineColor = settings.m_MediumPriorityColor,
                m_DashColor = settings.m_HighPriorityColor,
                m_Tooltips = s_Tooltips(__instance),
                m_OverlayBuffer = overlayRenderSystem.GetBuffer(out JobHandle overlayDeps),
            }, JobHandle.CombineDependencies(tooltipDeps, overlayDeps));
            curves.Dispose(jobHandle);
            dashes.Dispose(jobHandle);

            overlayRenderSystem.AddBufferWriter(jobHandle);
            tooltipDeps = jobHandle;
            s_JobHandle = jobHandle;
        }

        // Same sizes and colors as the vanilla lines: a thin one on the terrain, thick dashes and a circle on each end.
        // Without the thick dashes where the line crosses another road or a bridge.
#if RELEASE
        [BurstCompile]
#endif
        private struct DrawJob : IJob
        {
            [ReadOnly] public NativeList<FollowRoadsPath.GuideCurve> m_Curves;
            [ReadOnly] public NativeList<FollowRoadsPath.GuideCurve> m_Dashes;
            [ReadOnly] public float3 m_End;
            [ReadOnly] public float3 m_Middle;
            [ReadOnly] public float m_Length;
            [ReadOnly] public float m_Width;
            [ReadOnly] public Color m_LineColor;
            [ReadOnly] public Color m_DashColor;

            public NativeList<GuideLinesSystem.TooltipInfo> m_Tooltips;
            public OverlayRenderSystem.Buffer m_OverlayBuffer;

            public void Execute()
            {
                for (int i = 0; i < m_Curves.Length; i++)
                {
                    FollowRoadsPath.GuideCurve guide = m_Curves[i];
                    OverlayRenderSystem.StyleFlags style = GetStyle(guide);
                    float2 roundness = new float2(i == 0 ? 1f : 0f, i == m_Curves.Length - 1 ? 1f : 0f);
                    m_OverlayBuffer.DrawCurve(m_LineColor, m_LineColor, 0f, style, guide.Curve, m_Width, roundness);
                }
                for (int i = 0; i < m_Dashes.Length; i++)
                {
                    FollowRoadsPath.GuideCurve guide = m_Dashes[i];
                    if (guide.Skipped) m_OverlayBuffer.DrawCurve(m_LineColor, m_LineColor, 0f, GetStyle(guide), guide.Curve, m_Width);
                    else m_OverlayBuffer.DrawCurve(m_DashColor, guide.Curve, m_Width * 3f);
                }
                m_OverlayBuffer.DrawCircle(m_DashColor, m_End, m_Width * 5f);

                float length = math.round(m_Length * 2f) / 2f;
                if (length > 0f)
                {
                    GuideLinesSystem.TooltipInfo tooltip = new GuideLinesSystem.TooltipInfo(GuideLinesSystem.TooltipType.Length, m_Middle, length);
                    m_Tooltips.Add(in tooltip);
                }
            }

            // Projected goes on the terrain, a bridge needs the real height.
            private static OverlayRenderSystem.StyleFlags GetStyle(FollowRoadsPath.GuideCurve guide)
                => guide.Elevated ? (OverlayRenderSystem.StyleFlags)0 : OverlayRenderSystem.StyleFlags.Projected;
        }
    }
}
