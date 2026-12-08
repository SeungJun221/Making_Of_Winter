using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace MakingOfWinter
{
    public sealed class WinterEnvironmentMotion : MonoBehaviour
    {
        public PlayableDirector director;
        public MeshFilter snowfall;
        public WinterSnowIndentations snowIndentations;
        public Transform lift;
        public Vector3[] cableLoop;
        public bool replaceForegroundSnow;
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
            if(!isActiveAndEnabled)
                return;
            double seconds = director != null ? director.time : 0;
            SampleSnow((float)seconds);
            if (snowIndentations != null)
                snowIndentations.Sample((float)seconds);
            if (map != lastMap)
            {
                HideReplacedGeometry(map);
                lastMap = map;
            }
            if (lift == null || cableLoop == null || cableLoop.Length < 3)
                return;
            course ??= new ChairCourse(lift,cableLoop);
            course.Sample((float)(LiftTimeAt(seconds) * liftSpeed));
        }

        public double LiftTimeAt(double timelineTime)
        {
            double liftTime = timelineTime;
            if (director != null && director.playableAsset is TimelineAsset timeline && timeline.markerTrack != null)
            {
                foreach (var marker in timeline.markerTrack.GetMarkers())
                    if (marker is SkiLiftTimeJump jump && jump.time <= timelineTime)
                        liftTime += Mathf.Max(0, jump.elapsedSeconds);
            }
            return liftTime;
        }

        public Vector3 ChairPosition(int index) => course.Position(index);

        public void HideReplacedGeometry(GameObject map)
        {
            if (map == null)
                return;
            foreach (var node in map.GetComponentsInChildren<Transform>(true))
                if (node.name == "SkiBG_Chairlift" ||
                    replaceForegroundSnow && node.name is "SkiResort_Foreground_Snow" or "SkiResort_Foreground_SnowShape")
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
                public float frontHeading;
            }

            public ChairCourse(Transform lift,Vector3[] cable)
            {
                this.lift = lift;
                rail=cable;
                distances=new float[rail.Length];
                for(var index=1;index<rail.Length;index++)
                    distances[index]=distances[index-1]+Vector3.Distance(rail[index-1],rail[index]);
                chairs = lift.Cast<Transform>().Where(node => node.name.StartsWith("SkiBG_Chair_", StringComparison.Ordinal))
                    .Select(node =>
                    {
                        var renderers = node.GetComponentsInChildren<Renderer>(true);
                        var hanger = renderers.First(r => r.name == "SkiBG_Chair_HangerShape");
                        var seat = renderers.First(r => r.name == "SkiBG_Chair_SeatShape");
                        var back = renderers.First(r => r.name == "SkiBG_Chair_BackShape");
                        var bounds = hanger.bounds;
                        var point = lift.InverseTransformPoint(new Vector3(bounds.center.x,bounds.max.y-.07f,bounds.center.z));
                        var front = lift.InverseTransformPoint(seat.bounds.center) -
                            lift.InverseTransformPoint(back.bounds.center);
                        return new Chair
                        {
                            transform = node,
                            anchor = point,
                            rest = node.localPosition,
                            rotation = node.localRotation,
                            distance = ClosestDistance(point),
                            frontHeading = Yaw(front),
                        };
                    }).ToArray();
            }

            private float ClosestDistance(Vector3 anchor)
            {
                var closest=float.PositiveInfinity;
                var distance=0f;
                for(var index=1;index<rail.Length;index++)
                {
                    var origin=rail[index-1];
                    var line=rail[index]-origin;
                    var t=Mathf.Clamp01(Vector3.Dot(anchor-origin,line)/line.sqrMagnitude);
                    var error=(anchor-origin-t*line).sqrMagnitude;
                    if(error>=closest)
                        continue;
                    closest=error;
                    distance=Mathf.Lerp(distances[index-1],distances[index],t);
                }
                return distance;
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

            private static float Yaw(Vector3 direction) =>
                Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;

            private float Heading(float distance) => Yaw(At(distance + .8f) - At(distance - .8f));

            public void Sample(float offset)
            {
                currentOffset = offset;
                foreach (var chair in chairs)
                {
                    var phase = chair.distance+offset;
                    var rotation = Quaternion.Euler(0, Mathf.DeltaAngle(chair.frontHeading, Heading(phase)), 0);
                    chair.transform.SetLocalPositionAndRotation(At(phase) + rotation*(chair.rest-chair.anchor), rotation*chair.rotation);
                }
            }

            public Vector3 Position(int index) => lift.TransformPoint(At(chairs[index].distance+currentOffset));
        }
    }
}
