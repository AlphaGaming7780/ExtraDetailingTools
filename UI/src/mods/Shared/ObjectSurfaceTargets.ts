// Mirrors ObjectSurfaceTarget in Snapping/SnapSurfaceTargets.cs, shared by the ObjectTool ExtraSnap and the Transform Tool.
export enum ObjectSurfaceTarget {
    Objects = 1 << 0,
    Decals = 1 << 1,
    Roads = 1 << 3,
    RoadWalls = 1 << 4,
    Pathways = 1 << 5,
    Tracks = 1 << 6,
    NetFences = 1 << 7,
    Water = 1 << 8,
    MovingObjects = 1 << 9, // Transform Tool only.
}

export const kObjectSurfaceTargets: { target: ObjectSurfaceTarget, key: string, icon: string, tooltip: string }[] = [
    { target: ObjectSurfaceTarget.Objects, key: "Objects", icon: "Media/Game/Icons/Props.svg", tooltip: "Snap to props and buildings." },
    { target: ObjectSurfaceTarget.Decals, key: "Decals", icon: "Media/Game/Icons/PropsDecals.svg", tooltip: "Snap to decals." },
    { target: ObjectSurfaceTarget.Roads, key: "Roads", icon: "Media/Game/Icons/Roads.svg", tooltip: "Snap to the top of roads, also on bridges." },
    { target: ObjectSurfaceTarget.RoadWalls, key: "RoadWalls", icon: "Media/Game/Icons/QuaySmall01.svg", tooltip: "Snap to the side walls of raised roads and the retaining walls of lowered roads." },
    { target: ObjectSurfaceTarget.Pathways, key: "Pathways", icon: "Media/Game/Icons/Pathways.svg", tooltip: "Snap to pedestrian paths." },
    { target: ObjectSurfaceTarget.Tracks, key: "Tracks", icon: "Media/Game/Icons/Train.svg", tooltip: "Snap to train, tram and subway tracks." },
    { target: ObjectSurfaceTarget.NetFences, key: "NetFences", icon: "Media/Game/Icons/Fences/LowWoodenPicketFence.svg", tooltip: "Snap to fences and hedges." },
    { target: ObjectSurfaceTarget.Water, key: "Water", icon: "Media/Game/Icons/Water.svg", tooltip: "Snap to the water surface." },
];
