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

using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA
{

    /// <summary>
    /// Finds the closest agent and the closest obstacle on the way of a ray.
    /// </summary>
    [BurstCompile]
    internal struct RaycastJob : IJobParallelFor
    {

        public AxisPair plane;

        /// <summary>Their boxes have to contain whole bodies.</summary>
        public AgentTree.View agents;
        public ObstacleTree.View staticObstacles;
        public ObstacleTree.View dynamicObstacles;

        // Versions are what makes a slot an id.
        [ReadOnly] public NativeArray<int> agentVersions;
        [ReadOnly] public NativeArray<ObstacleSlot> obstacles;

        [ReadOnly] public NativeArray<ORCARaycast> rays;
        [WriteOnly] public NativeArray<ORCARaycastHit> hits;

        public void Execute(int index)
        {

            ORCARaycast ray = rays[index];
            ORCARaycastHit hit = default;
            float2 direction = normalizesafe(Geometry.ZeroIfNotFinite(plane.Flatten(ray.direction)));

            if (ray.distance > 0f && any(direction != 0f))
            {

                var line = new FlatRay(
                    plane.Flatten(ray.origin), direction, min(ray.distance, 1e15f), plane.Elevation(ray.origin), ~(uint)ray.layerIgnore, ray.twoSided);

                if ((ray.filter & RaycastFilter.AGENTS) != 0)
                {
                    var query = new AgentRayQuery(agents, line);
                    agents.tree.Run(ref query);
                    if (query.hit != -1)
                    {
                        int slot = agents.slots[query.hit];
                        hit.agent = new AgentId(slot, agentVersions[slot]);
                        hit.agentPoint = plane.Lift(line.origin + direction * query.limit, line.elevation);
                    }
                }

                var segments = new SegmentRayQuery(line);
                if ((ray.filter & RaycastFilter.OBSTACLE_STATIC) != 0) { segments.Run(staticObstacles); }
                if ((ray.filter & RaycastFilter.OBSTACLE_DYNAMIC) != 0) { segments.Run(dynamicObstacles); }
                if (segments.hitSlot != -1)
                {
                    hit.obstacle = new ObstacleId(segments.hitSlot, obstacles[segments.hitSlot].version);
                    hit.obstaclePoint = plane.Lift(line.origin + direction * segments.limit, line.elevation);
                }

            }

            hits[index] = hit;

        }

    }

    internal readonly struct FlatRay
    {

        public readonly float2 origin;
        public readonly float2 direction;
        public readonly float distance;
        public readonly float elevation;
        public readonly uint layers;
        public readonly bool twoSided;
        readonly float2 m_invDirection;

        public FlatRay(float2 origin, float2 direction, float distance, float elevation, uint layers, bool twoSided)
        {
            this.origin = origin;
            this.direction = direction;
            this.distance = distance;
            this.elevation = elevation;
            this.layers = layers;
            this.twoSided = twoSided;
            m_invDirection = 1f / select(direction, 1e-15f, abs(direction) < 1e-15f);
        }

        /// <summary>
        /// Distance at which the ray enters each box, infinitely far if it doesn't.
        /// </summary>
        public float4 Enter(in Box4 boxes)
        {
            bool2 forward = m_invDirection >= 0f;
            float4 enterX = ((forward.x ? boxes.minX : boxes.maxX) - origin.x) * m_invDirection.x;
            float4 enterY = ((forward.y ? boxes.minY : boxes.maxY) - origin.y) * m_invDirection.y;
            float4 exitX = ((forward.x ? boxes.maxX : boxes.minX) - origin.x) * m_invDirection.x;
            float4 exitY = ((forward.y ? boxes.maxY : boxes.minY) - origin.y) * m_invDirection.y;
            float4 enter = max(0f, max(enterX, enterY));
            return select(float.MaxValue, enter, enter <= min(exitX, exitY));
        }

    }

    /// <summary>
    /// Looks for the first agent hit by a ray.
    /// </summary>
    internal struct AgentRayQuery : IBoxQuery
    {

        readonly AgentTree.View m_agents;
        readonly FlatRay m_ray;

        public int hit;
        /// <summary>Distance of the hit.</summary>
        public float limit { get; private set; }

        public AgentRayQuery(AgentTree.View agents, in FlatRay ray)
        {
            m_agents = agents;
            m_ray = ray;
            hit = -1;
            limit = ray.distance;
        }

        public float4 Cost(in Box4 boxes) { return m_ray.Enter(boxes); }

        public void Visit(int leaf)
        {
            int first = leaf * BoxTree.k_LeafSize, end = min(first + BoxTree.k_LeafSize, m_agents.count);
            for (int i = first; i < end; i++)
            {

                AgentBody agent = m_agents.bodies[i];
                if ((agent.layers & m_ray.layers) == 0 || m_ray.elevation < agent.bottom || m_ray.elevation > agent.top) { continue; }

                // Where the ray is the closest to the center, then how far from there it goes through the surface.
                float2 center = agent.position - m_ray.origin;
                float closest = dot(center, m_ray.direction);
                float halfChordSq = agent.radius * agent.radius - lengthsq(center - closest * m_ray.direction);
                if (halfChordSq < 0f) { continue; }

                float halfChord = sqrt(halfChordSq), distance = closest - halfChord;
                if (distance < 0f)
                {
                    // Behind, or around the origin.
                    if (!m_ray.twoSided || closest + halfChord < 0f) { continue; }
                    distance = closest + halfChord;
                }

                if (distance < limit)
                {
                    limit = distance;
                    hit = i;
                }

            }
        }

    }

    /// <summary>
    /// Looks for the first obstacle hit by a ray.
    /// </summary>
    internal struct SegmentRayQuery : IBoxQuery
    {

        readonly FlatRay m_ray;
        NativeArray<ObstacleSegment> m_segments;

        public int hitSlot;
        /// <summary>Distance of the hit.</summary>
        public float limit { get; private set; }

        public SegmentRayQuery(in FlatRay ray)
        {
            m_ray = ray;
            m_segments = default;
            hitSlot = -1;
            limit = ray.distance;
        }

        public void Run(in ObstacleTree.View obstacles)
        {
            m_segments = obstacles.segments;
            obstacles.tree.Run(ref this);
        }

        public float4 Cost(in Box4 boxes) { return m_ray.Enter(boxes); }

        public void Visit(int leaf)
        {
            int first = leaf * BoxTree.k_LeafSize, end = min(first + BoxTree.k_LeafSize, m_segments.Length);
            for (int i = first; i < end; i++)
            {

                ObstacleSegment segment = m_segments[i];
                if ((segment.layers & m_ray.layers) == 0 || m_ray.elevation < segment.bottom || m_ray.elevation > segment.top) { continue; }

                // Positive when coming from the right of the segment, the side agents can't walk through.
                float2 ab = segment.b - segment.a, toA = segment.a - m_ray.origin;
                float facing = Geometry.Det(ab, m_ray.direction);
                if (facing == 0f || (facing < 0f && !m_ray.twoSided)) { continue; }

                float distance = Geometry.Det(ab, toA) / facing;
                float along = Geometry.Det(m_ray.direction, toA) / facing;

                if (distance >= 0f && distance < limit && along >= 0f && along <= 1f)
                {
                    limit = distance;
                    hitSlot = segment.slot;
                }

            }
        }

    }

}
