using Colossal.Collections;
using Game.Common;
using Game.Net;
using Game.Tools;
using System;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace ExtraDetailingTools.Snapping
{
    // What the surface snap can hit. Filtered in the raycast, not after the hit.
    [Flags]
    public enum ObjectSurfaceTarget : uint
    {
        None,
        Objects         = 1 << 0,   // Props and buildings meshes.
        Decals          = 1 << 1,   // Not exposed by the Transform Tool.
        // 1 << 2: unused (was the building lots).
        Roads           = 1 << 3,   // Top of the roads.
        RoadWalls       = 1 << 4,   // Side walls of the raised roads (custom test, the raycast doesn't hit them).
        Pathways        = 1 << 5,
        Tracks          = 1 << 6,   // Train, tram and subway tracks.
        NetFences       = 1 << 7,   // Fences and hedges.
        Water           = 1 << 8,
        MovingObjects   = 1 << 9,   // Transform Tool only.
        Default         = Objects | Roads | RoadWalls | NetFences,
        TransformToolDefault = Default | Tracks | Water | MovingObjects,
    }

    // Surface snap of the ObjectTool (Object Surface) and of the Transform Tool (sphere handle): a new surface goes here, for both.
    public static class SnapSurfaceTargets
    {
        // Net layers of the targets that are a net top.
        public static Layer GetNetLayers(ObjectSurfaceTarget targets)
        {
            Layer layers = Layer.None;
            if ((targets & ObjectSurfaceTarget.Roads) != 0) layers |= Layer.Road | Layer.PublicTransportRoad;
            if ((targets & ObjectSurfaceTarget.Pathways) != 0) layers |= Layer.Pathway;
            if ((targets & ObjectSurfaceTarget.Tracks) != 0) layers |= Layer.TrainTrack | Layer.TramTrack | Layer.SubwayTrack;
            return layers;
        }

        // Adds the targets to the tool raycast. The terrain and the collision mask are up to the tool.
        public static void AddToRaycast(ToolRaycastSystem raycastSystem, ObjectSurfaceTarget targets, bool editorMode)
        {
            if ((targets & ObjectSurfaceTarget.Objects) != 0)
            {
                raycastSystem.typeMask |= TypeMask.StaticObjects;
                if (editorMode)
                {
                    raycastSystem.raycastFlags |= RaycastFlags.Placeholders;
                }
            }
            // Decals are hits of the static objects raycast.
            if ((targets & ObjectSurfaceTarget.Decals) != 0)
            {
                raycastSystem.typeMask |= TypeMask.StaticObjects;
                raycastSystem.raycastFlags |= RaycastFlags.Decals;
            }
            if ((targets & ObjectSurfaceTarget.MovingObjects) != 0)
            {
                raycastSystem.typeMask |= TypeMask.MovingObjects;
            }

            // NetFence sides / tops (vertical plane hit since 1.6.5): SnapNetFence. Other nets: SnapNetSurface.
            Layer netLayers = GetNetLayers(targets);
            if ((targets & ObjectSurfaceTarget.NetFences) != 0) netLayers |= Layer.NetFence;
            if (netLayers != Layer.None)
            {
                raycastSystem.typeMask |= TypeMask.Net;
                raycastSystem.netLayerMask |= netLayers;
            }
            if ((targets & ObjectSurfaceTarget.Water) != 0)
            {
                raycastSystem.typeMask |= TypeMask.Water;
            }
        }

        // Burst compatible. The surfaces compete in bestSnapPosition, water is up to the tool (no entity to snap to).
        // m_OriginalEntity can be a net: see SnapNetSurface.ClearOriginal.
        public static void Snap(ref SnapContext context, NativeQuadTree<Entity, QuadTreeBoundsXZ> netSearchTree, ObjectSurfaceTarget targets, float3 viewOrigin, ControlPoint controlPoint, ref ControlPoint bestSnapPosition)
        {
            // The raycast may hit objects for another snap (Object Side): keep them only when they are a target.
            if ((targets & (ObjectSurfaceTarget.Objects | ObjectSurfaceTarget.Decals | ObjectSurfaceTarget.MovingObjects)) != 0)
            {
                SnapObjectSurface.SnapSurface(ref context, controlPoint, ref bestSnapPosition);
            }
            // Objects owned by a net (pillars...): the raycast gives the net as hit entity.
            if ((targets & ObjectSurfaceTarget.Objects) != 0)
            {
                SnapNetSurface.SnapObject(ref context, controlPoint, ref bestSnapPosition);
            }
            if ((targets & ObjectSurfaceTarget.NetFences) != 0)
            {
                SnapNetFence.Snap(ref context, controlPoint, viewOrigin, ref bestSnapPosition);
            }
            Layer netLayers = GetNetLayers(targets);
            if (netLayers != Layer.None)
            {
                SnapNetSurface.SnapTop(ref context, controlPoint, netLayers, ref bestSnapPosition);
            }
            // Walls, and the roads of trenches hidden under the terrain height map.
            bool walls = (targets & ObjectSurfaceTarget.RoadWalls) != 0;
            if (walls || netLayers != Layer.None)
            {
                SnapNetSurface.SnapWall(ref context, netSearchTree, viewOrigin, controlPoint, walls, netLayers, ref bestSnapPosition);
            }
        }
    }
}
