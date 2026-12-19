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
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA
{

    /// <summary>
    /// Finds the closest neighbors of agents.
    /// <para>
    /// This is where a step spends most of its time, so it takes advantage of two things. Agents of a same leaf have about
    /// the same surroundings: the tree is searched once for all of them. And these surroundings hardly change between two steps:
    /// how far the neighbors of an agent were the last time tells how far to look. When that turns out to be wrong,
    /// the agent gets a search of its own, so the result is always the actual closest neighbors.
    /// </para>
    /// </summary>
    internal unsafe struct NeighborSearch
    {

        const int k_MaxLeaves = 128;

        readonly AgentTree.View m_agents;
        readonly BoxTree m_tree;
        readonly float m_deltaTime;
        NativeArray<float> m_reaches;

        // Leaves around the current one.
        UnsafeList<int> m_leaves;
        bool m_hasLeaves;

        // Neighbors before sorting them.
        UnsafeList<int> m_candidates;
        UnsafeList<float> m_distances;
        UnsafeList<int> m_ranks;

        /// <summary>
        /// What the last search found, closest first.
        /// </summary>
        public UnsafeList<int> neighbors;

        /// <param name="reaches">
        /// By slot, distance of the furthest neighbor of each agent during the last step. 0 if there wasn't any.
        /// </param>
        public NeighborSearch(in AgentTree.View agents, NativeArray<float> reaches, float deltaTime)
        {
            m_agents = agents;
            m_tree = agents.tree;
            m_deltaTime = deltaTime;
            m_reaches = reaches;
            m_leaves = new UnsafeList<int>(k_MaxLeaves, Allocator.Temp);
            m_hasLeaves = false;
            m_candidates = new UnsafeList<int>(64, Allocator.Temp);
            m_distances = new UnsafeList<float>(64, Allocator.Temp);
            m_ranks = new UnsafeList<int>(64, Allocator.Temp);
            neighbors = new UnsafeList<int>(32, Allocator.Temp);
        }

        static float Range(in AgentSettings agent)
        {
            return clamp(agent.radius + agent.neighborDist, 0f, 1e15f);
        }

        /// <summary>
        /// How far the neighbors of an agent should be, given where they were and the distance everyone could have travelled since.
        /// </summary>
        float ExpectedReach(int slot, in AgentSettings agent)
        {
            float reach = m_reaches[slot];
            return reach > 0f ? min(reach + 2f * agent.maxSpeed * m_deltaTime, Range(agent)) : 0f;
        }

        /// <summary>
        /// Get ready to look for neighbors of the agents of that leaf.
        /// </summary>
        public void MoveTo(int leaf, NativeArray<AgentSettings> settings)
        {

            float2 low = Box4.k_Far, high = -Box4.k_Far;
            float reach = 0f;

            int first = leaf * BoxTree.k_LeafSize, end = min(first + BoxTree.k_LeafSize, m_agents.count);
            for (int index = first; index < end; index++)
            {
                int slot = m_agents.slots[index];
                float2 position = m_agents.bodies[index].position;
                low = min(low, position);
                high = max(high, position);
                reach = max(reach, ExpectedReach(slot, settings[slot]));
            }

            m_leaves.Clear();
            var query = new LeavesAroundQuery(low, high, reach, m_leaves);
            m_tree.Run(ref query);
            m_leaves = query.leaves;
            m_hasLeaves = !query.isFull;

        }

        /// <summary>
        /// Find the closest neighbors of an agent of the current leaf.
        /// </summary>
        public void Run(int index, in AgentBody body, in AgentSettings agent)
        {

            int slot = m_agents.slots[index], maxCount = min(agent.maxNeighbors, m_agents.count - 1);
            uint layers = ~(uint)agent.layerIgnore;
            float range = Range(agent), reach = ExpectedReach(slot, agent);

            neighbors.Clear();
            if (maxCount <= 0) { return; }

            bool isFound = m_hasLeaves && reach > 0f
                && Collect(index, body, layers, reach, 2 * maxCount + 16)
                && (m_candidates.Length >= maxCount || reach >= range);

            if (isFound)
            {
                Sort(maxCount, ref reach);
            }
            else
            {
                neighbors.Resize(maxCount);
                m_distances.Resize(maxCount);
                var query = new NeighborQuery(m_agents, index, body, layers, range, neighbors.Ptr, m_distances.Ptr, maxCount);
                m_tree.Run(ref query);
                neighbors.Resize(query.count);
                reach = sqrt(query.limit);
            }

            m_reaches[slot] = reach;

        }

        /// <summary>
        /// List everyone within reach, as long as they are in the leaves around.
        /// </summary>
        /// <returns>False if there are too many of them.</returns>
        bool Collect(int self, in AgentBody body, uint layers, float reach, int maxCount)
        {

            m_candidates.Resize(maxCount);
            m_distances.Resize(maxCount);
            int* candidates = m_candidates.Ptr;
            float* distances = m_distances.Ptr;
            float reachSq = reach * reach;
            int count = 0;

            for (int i = 0; i < m_leaves.Length; i++)
            {

                LeafPositions positions = m_agents.leaves[m_leaves[i]];
                float4x2 x = positions.x - body.position.x, y = positions.y - body.position.y;
                float4x2 distSq = x * x + y * y;

                for (int hits = bitmask(distSq.c0 < reachSq) | bitmask(distSq.c1 < reachSq) << 4; hits != 0; hits &= hits - 1)
                {
                    int lane = tzcnt(hits), index = m_leaves[i] * BoxTree.k_LeafSize + lane;
                    if (index == self || !m_agents.bodies[index].IsInTheWayOf(body, layers)) { continue; }
                    if (count == maxCount) { return false; }

                    candidates[count] = index;
                    distances[count] = ((float*)&distSq)[lane];
                    count++;
                }

            }

            m_candidates.Resize(count);
            m_distances.Resize(count);
            return true;

        }

        /// <summary>
        /// Keep the closest candidates.
        /// </summary>
        void Sort(int maxCount, ref float reach)
        {

            int count = m_candidates.Length;
            m_ranks.Resize(count);
            Rank(m_distances.Ptr, m_ranks.Ptr, count);

            neighbors.Resize(min(count, maxCount));
            for (int i = 0; i < count; i++)
            {
                int rank = m_ranks[i];
                if (rank < maxCount) { neighbors[rank] = m_candidates[i]; }
                if (rank == maxCount - 1) { reach = sqrt(m_distances[i]); }
            }

        }

        /// <summary>
        /// Find the place of each distance once sorted, by counting how many are smaller.
        /// It is a lot more comparisons than sorting them, but many are done at once and none has to be predicted.
        /// </summary>
        static void Rank([NoAlias] float* distances, [NoAlias] int* ranks, int count)
        {
            UnsafeUtility.MemClear(ranks, count * sizeof(int));
            for (int i = 0; i < count; i++)
            {
                float distance = distances[i];
                int closerCount = 0;
                for (int j = i + 1; j < count; j++)
                {
                    int isCloser = distances[j] < distance ? 1 : 0;
                    closerCount += isCloser;
                    ranks[j] += 1 - isCloser;
                }
                ranks[i] += closerCount;
            }
        }

    }

    /// <summary>
    /// Lists the leaves within a distance of a box.
    /// </summary>
    internal struct LeavesAroundQuery : IBoxQuery
    {

        readonly float2 m_low, m_high;

        public UnsafeList<int> leaves;
        /// <summary>
        /// Whether there are more leaves than the capacity of the list.
        /// </summary>
        public bool isFull;

        public float limit { get; }

        public LeavesAroundQuery(float2 low, float2 high, float distance, in UnsafeList<int> leaves)
        {
            m_low = low;
            m_high = high;
            limit = distance * distance;
            this.leaves = leaves;
            isFull = false;
        }

        public float4 Cost(in Box4 boxes) { return boxes.DistanceSq(m_low, m_high); }

        public void Visit(int leaf)
        {
            if (leaves.Length < leaves.Capacity) { leaves.AddNoResize(leaf); }
            else { isFull = true; }
        }

    }

    /// <summary>
    /// Looks for the closest agents around one of them, without knowing how far they may be.
    /// </summary>
    internal unsafe struct NeighborQuery : IBoxQuery
    {

        readonly AgentTree.View m_agents;
        readonly int m_self;
        readonly AgentBody m_body;
        readonly uint m_layers;

        // Results, closest first.
        readonly int* m_neighbors;
        readonly float* m_distances;
        readonly int m_maxCount;
        public int count;

        public float limit { get; private set; }

        public NeighborQuery(
            in AgentTree.View agents, int self, in AgentBody body, uint layers, float range, int* neighbors, float* distances, int maxCount)
        {
            m_agents = agents;
            m_self = self;
            m_body = body;
            m_layers = layers;
            m_neighbors = neighbors;
            m_distances = distances;
            m_maxCount = maxCount;
            count = 0;
            limit = range * range;
        }

        public float4 Cost(in Box4 boxes) { return boxes.DistanceSq(m_body.position, m_body.position); }

        public void Visit(int leaf)
        {

            LeafPositions positions = m_agents.leaves[leaf];
            float4x2 x = positions.x - m_body.position.x, y = positions.y - m_body.position.y;
            float4x2 distSq = x * x + y * y;

            for (int hits = bitmask(distSq.c0 < limit) | bitmask(distSq.c1 < limit) << 4; hits != 0; hits &= hits - 1)
            {

                int lane = tzcnt(hits), index = leaf * BoxTree.k_LeafSize + lane;
                float distance = ((float*)&distSq)[lane];

                if (distance >= limit || index == m_self || !m_agents.bodies[index].IsInTheWayOf(m_body, m_layers)) { continue; }

                int at = count < m_maxCount ? count++ : m_maxCount - 1;
                while (at > 0 && distance < m_distances[at - 1])
                {
                    m_distances[at] = m_distances[at - 1];
                    m_neighbors[at] = m_neighbors[at - 1];
                    at--;
                }
                m_distances[at] = distance;
                m_neighbors[at] = index;

                if (count == m_maxCount) { limit = m_distances[m_maxCount - 1]; }

            }

        }

    }

}
