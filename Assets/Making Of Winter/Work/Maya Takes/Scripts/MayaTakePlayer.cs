using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEngine;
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

        private struct Surface
        {
            public Mesh mesh;
            public MeshRenderer renderer;
            public Vector3[] vertices;
            public Vector3[] normals;
            public bool excludeFromRender;
        }

        private MayaTakeAsset playing;
        private FileStream sampleFile;
        private BinaryReader fileReader;
        private long[] frameOffsets;
        private byte[] compressedBytes;
        private byte[] sampleBytes;
        private Surface[] surfaces;
        private GameObject visibleTake;
        private int lastFrame = -1;
        private readonly Dictionary<string, (Transform transform, Vector3 position, Quaternion rotation)> placed = new();

        public GameObject VisibleTake => visibleTake;

        private void OnEnable()
        {
            ShowEditorPreview();
        }

        private void OnDisable()
        {
            Clear();
        }

        public void ShowEditorPreview()
        {
            if (!Application.isPlaying && isActiveAndEnabled && editorPreview != null)
                Sample(editorPreview, editorPreviewFrame);
        }

        public void RefreshEditorPreview()
        {
            Clear();
            if (editorPreview != null)
                ShowEditorPreview();
            else
                ShowGap();
            SampleEnvironment();
        }

        public void SampleEnvironment()
        {
            if (environment == null)
                return;
            environment.Sample(fallbackMap != null && fallbackMap.activeSelf ? fallbackMap : visibleTake);
        }

        public void Sample(MayaTakeAsset take, int frame)
        {
            if (take == null || take.layout == null || take.frameCount == 0)
                return;
            if (take != playing || visibleTake == null)
                Open(take);
            frame = Mathf.Clamp(frame, 0, frameOffsets.Length - 1);
            if (frame == lastFrame)
                return;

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
                    surface.renderer.enabled = visible && !surface.excludeFromRender;
                    if (!visible)
                        continue;
                    if (surface.excludeFromRender)
                    {
                        stream.Position += 24 + 9 * surface.vertices.Length;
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

        private void Open(MayaTakeAsset take)
        {
            Clear();
            try
            {
                var path = Path.Combine(Application.streamingAssetsPath, take.sampleFile);
                sampleFile = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                fileReader = new BinaryReader(sampleFile);
                if (new string(fileReader.ReadChars(4)) != "MT02" || fileReader.ReadInt32() != take.frameCount)
                    throw new InvalidDataException($"Maya frame cache does not match {take.name}");
                frameOffsets = new long[take.frameCount];
                for (int index = 0; index < frameOffsets.Length; index++)
                    frameOffsets[index] = fileReader.ReadInt64();

                visibleTake = Instantiate(take.layout, transform, false);
                visibleTake.name = take.name;
                visibleTake.hideFlags = HideFlags.DontSave;
                var slots = visibleTake.GetComponentsInChildren<MayaSampleSurface>(true).OrderBy(item => item.index).ToArray();
                surfaces = new Surface[slots.Length];
                for (int index = 0; index < slots.Length; index++)
                {
                    if (slots[index].index != index)
                        throw new InvalidDataException($"Maya frame slots are out of order in {take.name}");
                    var filter = slots[index].GetComponent<MeshFilter>();
                    var mesh = Instantiate(filter.sharedMesh);
                    mesh.hideFlags = HideFlags.DontSave;
                    mesh.MarkDynamic();
                    filter.sharedMesh = mesh;
                    surfaces[index] = new Surface { mesh = mesh, renderer = slots[index].GetComponent<MeshRenderer>(),
                        vertices = new Vector3[mesh.vertexCount], normals = new Vector3[mesh.vertexCount],
                        excludeFromRender = slots[index].excludeFromRender };
                }
                if (fallbackMap != null)
                    fallbackMap.SetActive(!take.containsMap);
                playing = take;
            }
            catch
            {
                Clear();
                throw;
            }
        }

        public void Clear()
        {
            fileReader?.Dispose();
            sampleFile?.Dispose();
            fileReader = null;
            sampleFile = null;
            playing = null;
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
            placed.Clear();
        }

        public void ShowGap()
        {
            if (visibleTake != null)
                Clear();
            if (keepFallbackInGaps && fallbackMap != null && !fallbackMap.activeSelf)
                fallbackMap.SetActive(true);
        }

        public void ResetPlacement()
        {
            foreach (var state in placed.Values)
            {
                if (state.transform != null)
                    state.transform.SetLocalPositionAndRotation(state.position, state.rotation);
            }
            placed.Clear();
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
