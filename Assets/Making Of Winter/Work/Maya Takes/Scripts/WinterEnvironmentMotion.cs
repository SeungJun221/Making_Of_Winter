using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Playables;

namespace MakingOfWinter
{
    public sealed class WinterEnvironmentMotion : MonoBehaviour
    {
        public PlayableDirector director;
        public MeshFilter snowfall;
        public Transform lift;
        [Min(0)] public float liftSpeed = 1.5f;
        [Range(0, 1000)] public int snowflakeCount = 760;

        private ChairCourse course;
        private GameObject lastMap;
        private Mesh snowMesh;
        private Vector3[] snowVertices;
        private Vector4[] origins;
        private float[] speeds;

        public int ActiveChairs => course?.Count ?? 0;
        public Vector3 FirstSnowflake => snowVertices == null || snowVertices.Length == 0 ? Vector3.zero : snowVertices[0];
        public int ActiveSnowflakes => snowMesh == null ? 0 : snowMesh.vertexCount / 4;

        public void Sample(GameObject map)
        {
            var seconds = director != null ? (float)director.time : 0;
            SampleSnow(seconds);
            if (lift == null)
                return;
            if (map != lastMap)
            {
                HideMapLift(map);
                lastMap = map;
            }
            course ??= new ChairCourse(lift);
            course.Sample(seconds * liftSpeed);
        }

        public Vector3 ChairPosition(int index) => course.Position(index);

        public static void HideMapLift(GameObject map)
        {
            if (map == null)
                return;
            foreach (var node in map.GetComponentsInChildren<Transform>(true))
                if (node.name == "SkiBG_Chairlift")
                    node.gameObject.SetActive(false);
        }

        private void SampleSnow(float seconds)
        {
            if (snowfall == null)
                return;
            if (snowVertices == null || snowVertices.Length != snowflakeCount*4)
            {
                ReleaseSnowMesh();
                snowMesh = new Mesh { name = "Snowfall animated mesh", hideFlags = HideFlags.DontSave };
                snowMesh.MarkDynamic();
                snowfall.sharedMesh = snowMesh;
                snowVertices = new Vector3[snowflakeCount*4];
                origins = new Vector4[snowflakeCount];
                speeds = new float[snowflakeCount];
                var uvs = new Vector2[snowVertices.Length];
                var colors = new Color32[snowVertices.Length];
                var indices = new int[snowflakeCount*6];
                var random = new System.Random(371);
                float Range(float lower, float upper) => Mathf.Lerp(lower, upper, (float)random.NextDouble());
                for (var index = 0; index < origins.Length; index++)
                {
                    origins[index] = new Vector4(Range(-48,48), Range(0,19), Range(-30,88), Range(0,Mathf.PI*2));
                    speeds[index] = Range(.85f,2.25f);
                    var color = new Color32(248,252,255,(byte)Range(155,240));
                    var vertex = index*4;
                    uvs[vertex]=Vector2.zero;
                    uvs[vertex+1]=Vector2.right;
                    uvs[vertex+2]=Vector2.one;
                    uvs[vertex+3]=Vector2.up;
                    for (var corner=0;corner<4;corner++)
                        colors[vertex+corner]=color;
                    var triangle=index*6;
                    indices[triangle]=vertex;
                    indices[triangle+1]=vertex+1;
                    indices[triangle+2]=vertex+2;
                    indices[triangle+3]=vertex;
                    indices[triangle+4]=vertex+2;
                    indices[triangle+5]=vertex+3;
                }
                snowMesh.vertices = snowVertices;
                snowMesh.uv = uvs;
                snowMesh.colors32 = colors;
                snowMesh.SetTriangles(indices,0,false);
                snowMesh.bounds = new Bounds(new Vector3(0,9.5f,29),new Vector3(98,20,122));
            }

            for (var index = 0; index < origins.Length; index++)
            {
                var origin = origins[index];
                var drift = Mathf.Sin(seconds*.75f + origin.w);
                var height = Mathf.Repeat(origin.y - seconds * speeds[index],19);
                var position = new Vector3(
                    Mathf.Repeat(origin.x + 48 + seconds*.38f + .37f*drift,96)-48,
                    height + .1f, origin.z + .25f*drift);
                var size = Mathf.Lerp(.05f,.142f,Mathf.PingPong(origin.w,.86f)/.86f);
                var vertex = index*4;
                snowVertices[vertex] = position + new Vector3(-size,-size,0);
                snowVertices[vertex+1] = position + new Vector3(size,-size,0);
                snowVertices[vertex+2] = position + new Vector3(size,size,0);
                snowVertices[vertex+3] = position + new Vector3(-size,size,0);
            }
            snowMesh.SetVertices(snowVertices,0,snowVertices.Length,UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds);
        }

        private void ReleaseSnowMesh()
        {
            if (snowMesh == null)
                return;
            if (Application.isPlaying)
                Destroy(snowMesh);
            else
                DestroyImmediate(snowMesh);
            snowMesh = null;
            snowVertices = null;
        }

        private void OnDisable() => ReleaseSnowMesh();

        private sealed class ChairCourse
        {
            private const int SamplesPerSegment = 16;
            private readonly Transform lift;
            private readonly Chair[] chairs = Array.Empty<Chair>();
            private readonly Vector3[] rail;
            private readonly float[] distances;
            private float currentOffset;
            public int Count => chairs.Length;

            private sealed class Chair
            {
                public Transform transform;
                public Vector3 anchor;
                public Vector3 rest;
                public Quaternion rotation;
                public float distance;
                public float tangent;
            }

            public ChairCourse(Transform lift)
            {
                this.lift = lift;
                var carriers = lift.Cast<Transform>().Where(node => node.name.StartsWith("SkiBG_Chair_", StringComparison.Ordinal))
                    .Select(node =>
                    {
                        var landmark = node.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name.Contains("Chair_Back"));
                        var point = landmark != null ? lift.InverseTransformPoint(landmark.bounds.center) : node.localPosition;
                        return new Chair { transform=node, anchor=point, rest=node.localPosition, rotation=node.localRotation };
                    }).ToArray();
                var up = carriers.Where(chair => !chair.transform.name.StartsWith("SkiBG_Chair__", StringComparison.Ordinal))
                    .OrderByDescending(chair => chair.anchor.z).ToArray();
                var down = carriers.Where(chair => chair.transform.name.StartsWith("SkiBG_Chair__", StringComparison.Ordinal))
                    .OrderBy(chair => chair.anchor.z).ToArray();
                if (up.Length < 2 || down.Length < 2)
                    return;
                var points = new List<Vector3>();
                var marks = new Dictionary<Chair,int>();
                void Mark(IEnumerable<Chair> line)
                {
                    foreach (var chair in line)
                    {
                        marks.Add(chair,points.Count);
                        points.Add(chair.anchor);
                    }
                }
                void Turn(Chair end, Chair otherEnd, Vector3 outward)
                {
                    var from = end.anchor + 12*outward;
                    var to = otherEnd.anchor + 12*outward;
                    var center = (from+to)*.5f;
                    var radial = from-center;
                    for (var index = 0; index <= 8; index++)
                    {
                        var angle = index*Mathf.PI/8;
                        points.Add(center + radial*Mathf.Cos(angle) + outward*(radial.magnitude*Mathf.Sin(angle)));
                    }
                }
                Mark(up);
                Turn(up.Last(),down.First(),(up.Last().anchor-up[up.Length-2].anchor).normalized);
                Mark(down);
                Turn(down.Last(),up.First(),(down.Last().anchor-down[down.Length-2].anchor).normalized);
                rail = SmoothLoop(points);
                distances = new float[rail.Length];
                for (var index = 1; index < rail.Length; index++)
                    distances[index] = distances[index-1] + Vector3.Distance(rail[index-1],rail[index]);
                chairs = carriers;
                foreach (var chair in chairs)
                {
                    chair.distance = distances[marks[chair]*SamplesPerSegment];
                    chair.tangent = Heading(chair.distance);
                }
            }

            private static Vector3[] SmoothLoop(List<Vector3> points)
            {
                var count = points.Count;
                var samples = new Vector3[count*SamplesPerSegment+1];
                for (var segment=0;segment<count;segment++)
                {
                    var before = points[(segment+count-1)%count];
                    var from = points[segment];
                    var to = points[(segment+1)%count];
                    var after = points[(segment+2)%count];
                    var startTangent = Vector3.ClampMagnitude((to-before)*.5f,Vector3.Distance(from,to));
                    var endTangent = Vector3.ClampMagnitude((after-from)*.5f,Vector3.Distance(from,to));
                    for (var step=0;step<SamplesPerSegment;step++)
                    {
                        var t = step/(float)SamplesPerSegment;
                        var squared = t*t;
                        var cubed = squared*t;
                        samples[segment*SamplesPerSegment+step] = (2*cubed-3*squared+1)*from + (cubed-2*squared+t)*startTangent +
                            (-2*cubed+3*squared)*to + (cubed-squared)*endTangent;
                    }
                }
                samples[samples.Length-1] = samples[0];
                return samples;
            }

            private Vector3 At(float distance)
            {
                distance = Mathf.Repeat(distance,distances.Last());
                var index = Array.BinarySearch(distances,distance);
                if (index >= 0)
                    return rail[index];
                index = ~index;
                return Vector3.Lerp(rail[index-1],rail[index],Mathf.InverseLerp(distances[index-1],distances[index],distance));
            }

            private float Heading(float distance)
            {
                var tangent = At(distance+.8f)-At(distance-.8f);
                return Mathf.Atan2(tangent.x,tangent.z)*Mathf.Rad2Deg;
            }

            public void Sample(float offset)
            {
                currentOffset = offset;
                foreach (var chair in chairs)
                {
                    var phase = chair.distance+offset;
                    var rotation = Quaternion.Euler(0,Mathf.DeltaAngle(chair.tangent, Heading(phase)),0);
                    chair.transform.SetLocalPositionAndRotation(At(phase) + rotation*(chair.rest-chair.anchor), rotation*chair.rotation);
                }
            }

            public Vector3 Position(int index) => lift.TransformPoint(At(chairs[index].distance+currentOffset));
        }
    }
}
