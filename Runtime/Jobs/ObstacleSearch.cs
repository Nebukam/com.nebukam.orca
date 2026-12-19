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
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA
{

    /// <summary>
    /// Finds the obstacles agents have to avoid.
    /// As for neighbors, trees are searched once for all the agents of a leaf.
    /// </summary>
    internal unsafe struct ObstacleSearch
    {

        struct Found : IComparable<Found>
        {
            public float distanceSq;
            public int index;

            public int CompareTo(Found other)
            {
                int order = distanceSq.CompareTo(other.distanceSq);
                return order != 0 ? order : index.CompareTo(other.index);
            }
        }

        readonly AgentTree.View m_agents;
        readonly ObstacleTree.View m_static, m_dynamic;
        readonly BoxTree m_staticTree, m_dynamicTree;

        UnsafeList<ObstacleSegment> m_around; // of one agent, or of all the ones of a leaf
        bool m_isShared;
        UnsafeList<Found> m_found;

        /// <summary>
        /// Number of segments found by the last search, closest first.
        /// </summary>
        public int count => m_found.Length;
        public ref readonly ObstacleSegment this[int index] => ref m_around.Ptr[m_found.Ptr[index].index];

        public ObstacleSearch(in AgentTree.View agents, in ObstacleTree.View staticObstacles, in ObstacleTree.View dynamicObstacles)
        {
            m_agents = agents;
            m_static = staticObstacles;
            m_dynamic = dynamicObstacles;
            m_staticTree = staticObstacles.tree;
            m_dynamicTree = dynamicObstacles.tree;
            m_around = new UnsafeList<ObstacleSegment>(32, Allocator.Temp);
            m_isShared = false;
            m_found = new UnsafeList<Found>(32, Allocator.Temp);
        }

        static float Range(in AgentSettings agent)
        {
            return clamp(agent.timeHorizonObst * agent.maxSpeed + agent.radiusObst, 0f, 1e15f);
        }

        /// <summary>
        /// Get ready to look for obstacles around the agents of that leaf.
        /// </summary>
        public void MoveTo(int leaf, NativeArray<AgentSettings> settings)
        {

            float2 low = Box4.k_Far, high = -Box4.k_Far;
            float range = 0f;

            int first = leaf * BoxTree.k_LeafSize, end = min(first + BoxTree.k_LeafSize, m_agents.count);
            for (int index = first; index < end; index++)
            {
                float2 position = m_agents.bodies[index].position;
                low = min(low, position);
                high = max(high, position);
                range = max(range, Range(settings[m_agents.slots[index]]));
            }

            // A leaf can have agents that are nowhere near each other. Better look around each of them, then.
            m_isShared = all(high - low <= 4f * range);
            if (m_isShared) { Gather(low, high, range); }

        }

        /// <summary>
        /// Find the segments an agent of the current leaf has to avoid.
        /// </summary>
        public void Run(in AgentBody body, in AgentSettings agent)
        {

            float range = Range(agent);
            uint layers = ~(uint)agent.layerIgnore;

            if (!m_isShared) { Gather(body.position, body.position, range); }

            m_found.Clear();
            for (int i = 0; i < m_around.Length; i++)
            {

                ref readonly ObstacleSegment segment = ref m_around.Ptr[i];
                if ((segment.layers & layers) == 0 || body.top < segment.bottom || body.bottom > segment.top) { continue; }

                // Agents can only see the right side.
                if (Geometry.LeftOf(segment.a, segment.b, body.position) >= 0f) { continue; }

                float distanceSq = Geometry.DistanceSqToSegment(segment.a, segment.b, body.position), reach = range + segment.thickness;
                if (distanceSq < reach * reach) { m_found.Add(new Found { distanceSq = distanceSq, index = i }); }

            }

            NativeSortExtension.Sort(m_found.Ptr, m_found.Length);

        }

        /// <summary>
        /// List the segments that could matter to someone in that box.
        /// </summary>
        void Gather(float2 low, float2 high, float range)
        {
            m_around.Clear();
            var query = new SegmentsAroundQuery(low, high, range, m_around);
            query.Run(m_static, m_staticTree);
            query.Run(m_dynamic, m_dynamicTree);
            m_around = query.results;
        }

    }

    /// <summary>
    /// Lists the segments within a distance of a box, and visible from there.
    /// </summary>
    internal struct SegmentsAroundQuery : IBoxQuery
    {

        readonly float2 m_low, m_high;
        readonly float m_range;
        NativeArray<ObstacleSegment> m_segments;

        public UnsafeList<ObstacleSegment> results;

        public float limit { get; }

        public SegmentsAroundQuery(float2 low, float2 high, float range, in UnsafeList<ObstacleSegment> results)
        {
            m_low = low;
            m_high = high;
            m_range = range;
            m_segments = default;
            limit = range * range;
            this.results = results;
        }

        public void Run(in ObstacleTree.View obstacles, in BoxTree tree)
        {
            m_segments = obstacles.segments;
            tree.Run(ref this);
        }

        public float4 Cost(in Box4 boxes) { return boxes.DistanceSq(m_low, m_high); }

        public void Visit(int leaf)
        {

            float2 center = 0.5f * (m_low + m_high), extents = 0.5f * (m_high - m_low);

            int first = leaf * BoxTree.k_LeafSize, end = min(first + BoxTree.k_LeafSize, m_segments.Length);
            for (int i = first; i < end; i++)
            {

                ObstacleSegment segment = m_segments[i];

                // Is the whole box on the left side?
                float2 ab = segment.b - segment.a;
                if (Geometry.LeftOf(segment.a, segment.b, center) - dot(abs(ab.yx), extents) >= 0f) { continue; }

                float reach = m_range + segment.thickness + length(extents);
                if (Geometry.DistanceSqToSegment(segment.a, segment.b, center) < reach * reach) { results.Add(segment); }

            }

        }

    }

}
