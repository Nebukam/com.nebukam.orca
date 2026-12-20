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
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA
{

    /// <summary>
    /// Finds the new velocity of 32 agents at a time, and moves them.
    /// </summary>
    [BurstCompile]
    internal unsafe struct SolveJob : IJobParallelFor
    {

        // A horizon of zero would mean reacting infinitely fast.
        const float k_MinTimeHorizon = 0.0001f;

        public AxisPair plane;
        public float deltaTime;

        public AgentTree.View agents;
        public ObstacleTree.View staticObstacles;
        public ObstacleTree.View dynamicObstacles;

        [ReadOnly] public NativeArray<AgentSettings> settings;
        [ReadOnly] public NativeArray<float3> prefVelocities;

        // Neighbors are read from the snapshot and each agent only writes its own slot.
        [NativeDisableParallelForRestriction] public NativeArray<float3> positions;
        [NativeDisableParallelForRestriction] public NativeArray<float3> velocities;

        /// <summary>
        /// How far each agent had to look for its neighbors during the last step. See <see cref="NeighborSearch"/>.
        /// </summary>
        [NativeDisableParallelForRestriction] public NativeArray<float> reaches;

        public void Execute(int block)
        {

            var neighborSearch = new NeighborSearch(agents, reaches, deltaTime);
            var obstacleSearch = new ObstacleSearch(agents, staticObstacles, dynamicObstacles);
            var lines = new LineList(32, Allocator.Temp);
            var scratch = new LineList(32, Allocator.Temp);

            int first = block * BoxTree.k_BlockSize, end = min(first + BoxTree.k_BlockSize, agents.count);

            for (int index = first; index < end; index++)
            {

                if (index % BoxTree.k_LeafSize == 0)
                {
                    neighborSearch.MoveTo(index / BoxTree.k_LeafSize, settings);
                    obstacleSearch.MoveTo(index / BoxTree.k_LeafSize, settings);
                }

                int slot = agents.slots[index];
                AgentSettings agent = settings[slot];
                if (!agent.navigationEnabled) { continue; }

                AgentBody body = agents.bodies[index];
                lines.Clear();

                obstacleSearch.Run(body, agent);
                AvoidObstacles(agent, body, obstacleSearch, ref lines);
                int obstacleLineCount = lines.length;

                neighborSearch.Run(index, body, agent);
                AvoidAgents(agent, body, index, neighborSearch.neighbors, ref lines);

                float2 velocity = LinearProgram.Solve(
                    lines, obstacleLineCount, max(0f, agent.maxSpeed),
                    Geometry.ZeroIfNotFinite(plane.Flatten(prefVelocities[slot])), ref scratch);

                positions[slot] += plane.Lift(velocity * deltaTime, 0f);
                velocities[slot] = plane.Lift(velocity, plane.Elevation(velocities[slot]));

            }

        }

        void AvoidObstacles(in AgentSettings agent, in AgentBody body, in ObstacleSearch obstacles, ref LineList lines)
        {

            float invTimeHorizon = 1f / max(agent.timeHorizonObst, k_MinTimeHorizon);

            for (int i = 0; i < obstacles.count; i++)
            {
                if (Constraints.TryAvoidSegment(
                    obstacles[i], body.position, body.velocity, agent.radiusObst, invTimeHorizon, lines, out ORCALine line))
                {
                    lines.Add(line);
                }
            }

        }

        void AvoidAgents(in AgentSettings agent, in AgentBody body, int index, in UnsafeList<int> neighbors, ref LineList lines)
        {

            float invTimeHorizon = 1f / max(agent.timeHorizon, k_MinTimeHorizon), invTimeStep = 1f / deltaTime;

            for (int i = 0; i < neighbors.Length; i += 4)
            {
                // Past the end, repeat the last one.
                int4 at = min(i + int4(0, 1, 2, 3), neighbors.Length - 1);
                int4 others = int4(neighbors[at.x], neighbors[at.y], neighbors[at.z], neighbors[at.w]);

                lines.AddFour(Constraints.AvoidAgents(
                    body, agents.bodies[others.x], agents.bodies[others.y], agents.bodies[others.z], agents.bodies[others.w],
                    invTimeHorizon, invTimeStep, index < others), min(4, neighbors.Length - i));
            }

        }

    }

}
