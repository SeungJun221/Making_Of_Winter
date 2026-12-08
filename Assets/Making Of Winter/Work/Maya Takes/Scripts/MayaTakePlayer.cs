using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEngine;
using UnityEngine.Playables;
using Object = UnityEngine.Object;

namespace MakingOfWinter
{
    [ExecuteAlways]
    public sealed class MayaTakePlayer : MonoBehaviour
    {
        public GameObject fallbackMap;
        public MayaTakeAsset editorPreview;
        public int editorPreviewFrame;
        public bool keepFallbackInGaps;
        public WinterEnvironmentMotion environment;
        public bool independentMap;
        public WinterEditableCast editableCast;
        public bool controlsEditorModels;

        private struct Surface
        {
            public Mesh mesh;
            public MeshRenderer renderer;
            public Vector3[] vertices;
            public Vector3[] normals;
            public int vertexCount;
            public bool excludeFromRender;
        }

        private MayaTakeAsset playing;
        private FileStream sampleFile;
        private BinaryReader fileReader;
        private long[] frameOffsets;
        private byte[] compressedBytes;
        private byte[] sampleBytes;
        private Surface[] surfaces;
        private (GameObject model, AnimationClip clip)[] fbxActors;
        private GameObject visibleTake;
        private PlayableGraph previewGraph;
        private bool previewingTimeline;
        private int lastFrame = -1;
        private readonly Dictionary<string, (Transform transform, Vector3 position, Quaternion rotation)> placed = new();
        private readonly List<CastTarget> castTargets = new();

        private sealed class CastTarget
        {
            public Transform node;
            public WinterEditableCast.Actor actor;
            public Vector3 position;
            public Quaternion rotation;
        }

        public GameObject VisibleTake => visibleTake;
        public MayaTakePlayable ActiveTimelineClip { get; private set; }

        private void OnEnable()
        {
            ShowEditorPreview();
        }

        private void OnDisable()
        {
            previewingTimeline = false;
            Clear();
        }

        private void Update()
        {
            if (previewingTimeline && !previewGraph.IsValid())
                RefreshEditorPreview();
        }

        public void BeginTimelineSample(PlayableGraph graph)
        {
            previewGraph = graph;
            previewingTimeline = true;
            ShowWorkspaceModels(false);
        }

        public void ShowEditorPreview()
        {
            if (!Application.isPlaying && isActiveAndEnabled && editorPreview != null)
            {
                ShowWorkspaceModels(false);
                Sample(editorPreview, editorPreviewFrame);
                ApplyActorControls();
            }
        }

        public void RefreshEditorPreview()
        {
            previewingTimeline = false;
            Clear();
            if (editorPreview != null)
                ShowEditorPreview();
            else
            {
                ShowGap();
                ShowWorkspaceModels(!Application.isPlaying);
            }
            SampleEnvironment();
        }

        public void ShowWorkspaceModels(bool visible)
        {
            if (controlsEditorModels && editableCast != null)
                editableCast.ShowModels(visible);
        }

        public void SampleEnvironment()
        {
            if (environment == null)
                return;
            environment.Sample(fallbackMap != null && fallbackMap.activeSelf ? fallbackMap : visibleTake);
        }

        public void Sample(MayaTakeAsset take, int frame, MayaTakePlayable timelineClip = null)
        {
            if (take == null || take.layout == null || take.frameCount == 0)
                return;
            RestoreActorControls();
            if (take != playing || visibleTake == null || timelineClip != ActiveTimelineClip)
                Open(take, timelineClip);
            frame = Mathf.Clamp(frame, 0, take.frameCount - 1);
            if (frame == lastFrame)
                return;

            if (fbxActors != null)
            {
                float seconds = frame / take.framesPerSecond;
                foreach (var actor in fbxActors)
                    actor.clip.SampleAnimation(actor.model, Mathf.Min(seconds, actor.clip.length));
            }
            if (sampleFile == null)
            {
                lastFrame = frame;
                return;
            }

            sampleFile.Position = frameOffsets[frame];
            int packedLength = fileReader.ReadInt32();
            int sampleLength = fileReader.ReadInt32();
            if (packedLength < 1 || sampleLength < 1 || packedLength > 64 * 1024 * 1024 || sampleLength > 64 * 1024 * 1024)
                throw new InvalidDataException($"Invalid frame size in {take.name}");
            Allocate(ref compressedBytes, packedLength);
            Allocate(ref sampleBytes, sampleLength);
            ReadExactly(sampleFile, compressedBytes, packedLength);
            using (var packed = new MemoryStream(compressedBytes, 0, packedLength, false))
            using (var unpack = new DeflateStream(packed, CompressionMode.Decompress))
                ReadExactly(unpack, sampleBytes, sampleLength);

            using (var stream = new MemoryStream(sampleBytes, 0, sampleLength, false))
            using (var sample = new BinaryReader(stream))
            {
                foreach (var surface in surfaces)
                {
                    bool visible = sample.ReadBoolean();
                    if(surface.renderer != null)
                        surface.renderer.enabled = visible && !surface.excludeFromRender;
                    if (!visible)
                        continue;
                    if (surface.excludeFromRender)
                    {
                        stream.Position += 24 + 9 * surface.vertexCount;
                        continue;
                    }
                    var minimum = ReadVector(sample);
                    var step = ReadVector(sample);
                    for (int index = 0; index < surface.vertices.Length; index++)
                    {
                        surface.vertices[index] = new Vector3(
                            minimum.x + step.x * sample.ReadUInt16(),
                            minimum.y + step.y * sample.ReadUInt16(),
                            minimum.z + step.z * sample.ReadUInt16());
                    }
                    for (int index = 0; index < surface.normals.Length; index++)
                        surface.normals[index] = new Vector3(sample.ReadSByte(), sample.ReadSByte(), sample.ReadSByte()) / 127f;
                    surface.mesh.SetVertices(surface.vertices);
                    surface.mesh.SetNormals(surface.normals);
                    surface.mesh.RecalculateBounds();
                }
                if (stream.Position != sampleLength)
                    throw new InvalidDataException($"Frame data does not match the Maya surfaces in {take.name}");
            }
            lastFrame = frame;
        }

        private void Open(MayaTakeAsset take, MayaTakePlayable timelineClip)
        {
            Clear();
            try
            {
                visibleTake = Instantiate(take.layout, transform, false);
                visibleTake.name = take.name;
                visibleTake.hideFlags = HideFlags.DontSave;
                ActiveTimelineClip = timelineClip;
                RefreshTimelineMaterials();
                if (fallbackMap != null && !independentMap)
                    fallbackMap.SetActive(!take.containsMap);
                bool hasCache = !string.IsNullOrEmpty(take.sampleFile);
                bool hasFbxActors = take.fbxActors is { Length: > 0 };
                if (hasFbxActors)
                    LoadFbxActors(take, registerCastTargets: !hasCache);
                if (!hasCache)
                {
                    if (!hasFbxActors)
                        throw new InvalidDataException($"No animation source is assigned to {take.name}");
                    playing = take;
                    return;
                }

                var path = Path.Combine(Application.streamingAssetsPath, take.sampleFile);
                sampleFile = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                fileReader = new BinaryReader(sampleFile);
                if (new string(fileReader.ReadChars(4)) != "MT02" || fileReader.ReadInt32() != take.frameCount)
                    throw new InvalidDataException($"Maya frame cache does not match {take.name}");
                frameOffsets = new long[take.frameCount];
                for (int index = 0; index < frameOffsets.Length; index++)
                    frameOffsets[index] = fileReader.ReadInt64();

                var slots = visibleTake.GetComponentsInChildren<MayaSampleSurface>(true).OrderBy(item => item.index).ToArray();
                var omitted = take.hiddenMapSurfaces ?? System.Array.Empty<MayaTakeAsset.HiddenMapSurface>();
                surfaces = new Surface[slots.Length+omitted.Length];
                foreach (var item in omitted)
                {
                    if(item.index<0 || item.index>=surfaces.Length || surfaces[item.index].vertexCount!=0 || item.vertexCount<1)
                        throw new InvalidDataException($"Invalid removed map surface in {take.name}");
                    surfaces[item.index] = new Surface { vertexCount=item.vertexCount, excludeFromRender=true };
                }
                foreach (var slot in slots)
                {
                    var index=slot.index;
                    if (index<0 || index>=surfaces.Length || surfaces[index].vertexCount!=0)
                        throw new InvalidDataException($"Maya frame slots are out of order in {take.name}");
                    var filter = slot.GetComponent<MeshFilter>();
                    var mesh = Instantiate(filter.sharedMesh);
                    mesh.hideFlags = HideFlags.DontSave;
                    mesh.MarkDynamic();
                    filter.sharedMesh = mesh;
                    surfaces[index] = new Surface { mesh = mesh, renderer = slot.GetComponent<MeshRenderer>(), vertexCount=mesh.vertexCount,
                        vertices = new Vector3[mesh.vertexCount], normals = new Vector3[mesh.vertexCount],
                        excludeFromRender = slot.excludeFromRender };
                }
                if (surfaces.Any(item=>item.vertexCount==0))
                    throw new InvalidDataException($"Missing Maya frame slots in {take.name}");
                if(editableCast!=null)
                    FindCastTargets(visibleTake.transform);
                playing = take;
            }
            catch
            {
                Clear();
                throw;
            }
        }

        public void RefreshTimelineMaterials(bool restoreDefaults = false)
        {
            if (visibleTake == null || ActiveTimelineClip == null)
                return;
            var overrides = ActiveTimelineClip.materialOverrides;
            if (!restoreDefaults && (overrides == null || overrides.Length == 0))
                return;
            var materials = new Dictionary<string, Material[]>();
            if (restoreDefaults)
            {
                var layout = ActiveTimelineClip.take.layout;
                foreach (var renderer in layout.GetComponentsInChildren<Renderer>(true))
                    materials[MayaTakeMaterialOverride.RendererPath(layout.transform, renderer)] = renderer.sharedMaterials;
            }
            if (overrides != null)
            {
                foreach (var assignment in overrides)
                    materials[assignment.rendererPath] = assignment.materials;
            }
            foreach (var renderer in visibleTake.GetComponentsInChildren<Renderer>(true))
            {
                var path = MayaTakeMaterialOverride.RendererPath(visibleTake.transform, renderer);
                if (materials.TryGetValue(path, out var slots))
                    renderer.sharedMaterials = slots;
            }
        }

        private void LoadFbxActors(MayaTakeAsset take, bool registerCastTargets)
        {
            fbxActors = new (GameObject, AnimationClip)[take.fbxActors.Length];
            for (int index = 0; index < fbxActors.Length; index++)
            {
                var source = take.fbxActors[index];
                var model = visibleTake.transform.Find(source.path);
                if (model == null || model.parent == visibleTake.transform || source.clip == null)
                    throw new InvalidDataException($"An FBX actor or clip is missing from {take.name}: {source.path}");
                fbxActors[index] = (model.gameObject, source.clip);
                if (editableCast == null || !registerCastTargets)
                    continue;
                var root = model.parent;
                if (castTargets.Exists(target => target.node == root))
                    continue;
                var control = source.isAdorabeezle ? editableCast.adorabeezle : editableCast.vanellope;
                castTargets.Add(new CastTarget
                {
                    node = root, actor = control, position = root.localPosition, rotation = root.localRotation,
                });
            }
        }

        public void Clear()
        {
            fileReader?.Dispose();
            sampleFile?.Dispose();
            fileReader = null;
            sampleFile = null;
            playing = null;
            ActiveTimelineClip = null;
            lastFrame = -1;
            if (visibleTake != null)
            {
                visibleTake.SetActive(false);
                Delete(visibleTake);
            }
            if (surfaces != null)
            {
                foreach (var surface in surfaces)
                {
                    if (surface.mesh != null)
                        Delete(surface.mesh);
                }
            }
            visibleTake = null;
            surfaces = null;
            fbxActors = null;
            placed.Clear();
            castTargets.Clear();
        }

        private void FindCastTargets(Transform root)
        {
            var renderers=root.GetComponentsInChildren<MeshRenderer>(true);
            if(renderers.Length==0)
                return;
            var actor = renderers.All(mesh=>mesh.name.StartsWith("Vanellope",System.StringComparison.OrdinalIgnoreCase))
                ? editableCast.vanellope
                : renderers.All(mesh=>mesh.name.StartsWith("Adorabeezle",System.StringComparison.OrdinalIgnoreCase))
                    ? editableCast.adorabeezle : null;
            if(actor!=null)
            {
                castTargets.Add(new CastTarget{node=root,actor=actor,position=root.localPosition,rotation=root.localRotation});
                return;
            }
            foreach(Transform child in root)
                FindCastTargets(child);
        }

        private void RestoreActorControls()
        {
            foreach(var target in castTargets)
                target.node.SetLocalPositionAndRotation(target.position,target.rotation);
        }

        public void ApplyActorControls()
        {
            foreach(var target in castTargets)
            {
                target.position=target.node.localPosition;
                target.rotation=target.node.localRotation;
                target.actor.Apply(target.node);
            }
        }

        public void ShowGap()
        {
            if (visibleTake != null)
                Clear();
            if (!independentMap && keepFallbackInGaps && fallbackMap != null && !fallbackMap.activeSelf)
                fallbackMap.SetActive(true);
        }

        public void ResetPlacement()
        {
            RestoreActorControls();
            foreach (var state in placed.Values)
            {
                if (state.transform != null)
                    state.transform.SetLocalPositionAndRotation(state.position, state.rotation);
            }
            placed.Clear();
            foreach (var target in castTargets)
            {
                target.position = target.node.localPosition;
                target.rotation = target.node.localRotation;
            }
        }

        public void ApplyPlacement(MayaPlacement[] placements, float time)
        {
            if (visibleTake == null || placements == null)
                return;
            foreach (var track in placements)
            {
                if (!placed.TryGetValue(track.path, out var state))
                {
                    var target = string.IsNullOrEmpty(track.path) ? visibleTake.transform : visibleTake.transform.Find(track.path);
                    if (target == null)
                        continue;
                    state = (target, target.localPosition, target.localRotation);
                    placed.Add(track.path, state);
                }
                if (track.keys == null || track.keys.Length == 0)
                    continue;
                var first = track.keys[0];
                var last = first;
                for (var index = 1; index < track.keys.Length; index++)
                {
                    last = track.keys[index];
                    if (time <= last.time)
                        break;
                    first = last;
                }
                var weight = last.time > first.time ? Mathf.InverseLerp(first.time, last.time, time) : 0;
                var rotation = Quaternion.Slerp(Quaternion.Euler(first.euler), Quaternion.Euler(last.euler), weight);
                var position = Vector3.Lerp(first.position, last.position, weight);
                state.transform.SetLocalPositionAndRotation(state.position + position - rotation * track.pivot, rotation * state.rotation);
            }
        }

        private static Vector3 ReadVector(BinaryReader reader) => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());

        private static void Allocate(ref byte[] buffer, int length)
        {
            if (buffer == null || buffer.Length < length)
                buffer = new byte[length];
        }

        private static void ReadExactly(Stream stream, byte[] buffer, int length)
        {
            int offset = 0;
            while (offset < length)
            {
                int read = stream.Read(buffer, offset, length - offset);
                if (read == 0)
                    throw new EndOfStreamException("The Maya frame cache is incomplete.");
                offset += read;
            }
        }

        private static void Delete(Object obj)
        {
            if (Application.isPlaying)
                Destroy(obj);
            else
                DestroyImmediate(obj);
        }
    }
}
