// Copyright (c) 2021 Timothé Lapetite - nebukam@gmail.com
// 
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
// 
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA
{

    /// <summary>
    /// An obstacle as it was given. Slots of removed obstacles are recycled, they are in use while their version is odd.
    /// </summary>
    internal struct ObstacleSlot
    {
        public int version;
        public bool isDynamic;
        public ObstacleSettings settings;
        public UnsafeList<float2> points;

        public bool isUsed => (version & 1) != 0;
    }

    /// <summary>
    /// A line going from a to b, with everything it takes to avoid it. A whole cache line.
    /// It can only be seen from its right side, hence the outline of a solid polygon being counter-clockwise.
    /// </summary>
    internal struct ObstacleSegment
    {
        public float2 a, b;
        public float2 dir;
        public float2 previousDir; // direction of the segment arriving on a
        public float2 nextDir;     // direction of the segment leaving from b
        public float thickness;
        public float bottom;
        public float top;
        public uint layers;
        public int slot;
        public bool convexA, convexB;

        /// <summary>
        /// Whether an agent aware of these layers would collide with this segment, if it was on it.
        /// </summary>
        public bool IsInTheWayOf(in AgentBody body, uint layers)
        {
            return Geometry.IsInTheWay(this.layers, bottom, top, layers, body.bottom, body.top);
        }

        /// <summary>
        /// Whether that ray would hit this segment, if it went through it.
        /// </summary>
        public bool IsInTheWayOf(in FlatRay ray)
        {
            return Geometry.IsInTheWay(layers, bottom, top, ray.layers, ray.elevation, ray.elevation);
        }
    }

    /// <summary>
    /// The segments of either all the static or all the dynamic obstacles, rebuilt only when some of them changed.
    /// </summary>
    internal struct ObstacleTree : IDisposable
    {

        readonly bool m_isDynamic;
        NativeList<ObstacleSegment> m_segments;
        NativeList<Box4> m_nodes;

        /// <summary>
        /// Whether obstacles changed since the last build.
        /// </summary>
        public bool isDirty;

        /// <summary>
        /// What jobs use to look for obstacles.
        /// </summary>
        public struct View
        {
            [ReadOnly] public NativeArray<ObstacleSegment> segments;
            [ReadOnly] public NativeArray<Box4> nodes;

            public BoxTree tree => new BoxTree(nodes, segments.Length);
        }

        /// <summary>
        /// Only valid in jobs depending on the last handle returned by Schedule.
        /// </summary>
        public View view => new View
        {
            segments = m_segments.AsDeferredJobArray(),
            nodes = m_nodes.AsDeferredJobArray()
        };

        /// <summary>
        /// Same thing from the main thread, once everything is completed.
        /// </summary>
        public View currentView => new View { segments = m_segments.AsArray(), nodes = m_nodes.AsArray() };

        public ObstacleTree(bool isDynamic)
        {
            m_isDynamic = isDynamic;
            m_segments = new NativeList<ObstacleSegment>(Allocator.Persistent);
            m_nodes = new NativeList<Box4>(Allocator.Persistent);
            isDirty = false;
        }

        public JobHandle Schedule(NativeArray<ObstacleSlot> obstacles, JobHandle dependsOn)
        {
            if (!isDirty) { return dependsOn; }
            isDirty = false;

            return new BuildJob
            {
                isDynamic = m_isDynamic,
                obstacles = obstacles,
                segments = m_segments,
                nodes = m_nodes
            }.Schedule(dependsOn);
        }

        public void Dispose()
        {
            m_segments.Dispose();
            m_nodes.Dispose();
        }

        [BurstCompile]
        struct BuildJob : IJob
        {

            // Points closer than that are the same one, squared.
            const float k_SamePointSq = 1e-8f;

            public bool isDynamic;
            [ReadOnly] public NativeArray<ObstacleSlot> obstacles;
            public NativeList<ObstacleSegment> segments;
            public NativeList<Box4> nodes;

            public void Execute()
            {

                var unsorted = new NativeList<ObstacleSegment>(64, Allocator.Temp);
                var points = new NativeList<float2>(16, Allocator.Temp);

                for (int slot = 0; slot < obstacles.Length; slot++)
                {
                    ObstacleSlot obstacle = obstacles[slot];
                    if (obstacle.isUsed && obstacle.isDynamic == isDynamic && obstacle.settings.collisionEnabled)
                    {
                        Split(obstacle, slot, points, unsorted);
                    }
                }

                Sort(unsorted.AsArray());
                BuildNodes();

            }

            static void Split(in ObstacleSlot obstacle, int slot, NativeList<float2> points, NativeList<ObstacleSegment> output)
            {

                ObstacleSettings settings = obstacle.settings;

                // Segments need a direction: get rid of successive identical points, including a last one closing the polygon.
                points.Clear();
                for (int i = 0; i < obstacle.points.Length; i++)
                {
                    float2 point = obstacle.points[i];
                    if (points.Length == 0 || distancesq(points[points.Length - 1], point) > k_SamePointSq) { points.Add(point); }
                }
                while (!settings.edge && points.Length > 1 && distancesq(points[points.Length - 1], points[0]) <= k_SamePointSq)
                {
                    points.RemoveAt(points.Length - 1);
                }

                int count = points.Length;
                if (count < 2) { return; }

                for (int i = 0, segmentCount = settings.edge ? count - 1 : count; i < segmentCount; i++)
                {

                    float2 a = points[i], b = points[(i + 1) % count];

                    // At both ends of an open path, do as if it was going back the way it came.
                    float2 previous = settings.edge && i == 0 ? b : points[(i + count - 1) % count];
                    float2 next = settings.edge && i == count - 2 ? a : points[(i + 2) % count];

                    output.Add(new ObstacleSegment
                    {
                        a = a,
                        b = b,
                        dir = normalize(b - a),
                        previousDir = normalize(a - previous),
                        nextDir = normalize(next - b),
                        convexA = Geometry.LeftOf(previous, a, b) >= 0f,
                        convexB = Geometry.LeftOf(a, b, next) >= 0f,
                        thickness = settings.thickness,
                        bottom = settings.baseline,
                        top = settings.baseline + settings.height,
                        layers = (uint)(settings.layerOccupation & ORCALayer.ANY),
                        slot = slot
                    });

                }

            }

            struct Centers : IPoints
            {
                public NativeArray<ObstacleSegment> segments;
                public float2 this[int index] => 0.5f * (segments[index].a + segments[index].b);
            }

            void Sort(NativeArray<ObstacleSegment> unsorted)
            {

                int count = unsorted.Length;
                var sort = new HilbertSort(count,
                    new NativeArray<ulong>(HilbertSort.BufferLength(count), Allocator.Temp, NativeArrayOptions.UninitializedMemory),
                    new NativeArray<ulong>(HilbertSort.BufferLength(count), Allocator.Temp, NativeArrayOptions.UninitializedMemory));

                var centers = new Centers { segments = unsorted };
                sort.Run(ref centers);
                segments.ResizeUninitialized(count);
                for (int i = 0; i < count; i++) { segments[i] = unsorted[sort[i]]; }

            }

            void BuildNodes()
            {

                nodes.ResizeUninitialized(BoxTree.NodeCount(segments.Length));

                for (int block = 0, i = 0; block < BoxTree.BlockCount(segments.Length); block++)
                {
                    Box4 node = Box4.Empty;
                    for (int lane = 0; lane < 4; lane++)
                    {
                        float2 low = Box4.k_Far, high = -Box4.k_Far;
                        for (int end = min(i + BoxTree.k_LeafSize, segments.Length); i < end; i++)
                        {
                            ObstacleSegment s = segments[i];
                            low = min(low, min(s.a, s.b) - s.thickness);
                            high = max(high, max(s.a, s.b) + s.thickness);
                        }
                        node.Set(lane, low, high);
                    }
                    nodes[block] = node;
                }

                new BoxTree(nodes.AsArray(), segments.Length).BuildUpperLevels();

            }

        }

    }

}
