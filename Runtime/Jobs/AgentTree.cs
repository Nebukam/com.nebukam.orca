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
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA
{

    /// <summary>
    /// All there is to know about an agent to avoid it. Half a cache line.
    /// </summary>
    internal struct AgentBody
    {
        public float2 position;
        public float2 velocity;
        public float radius;
        public float bottom;
        public float top;
        public uint layers; // only the ones of ORCALayer.ANY, and none if its collisions are disabled

        /// <summary>
        /// Whether an agent aware of these layers would collide with this one, if they were at the same position on the plane.
        /// </summary>
        public bool IsInTheWayOf(in AgentBody other, uint layers)
        {
            return Geometry.IsInTheWay(this.layers, bottom, top, layers, other.bottom, other.top);
        }

        /// <summary>
        /// Whether that ray would hit this agent, if it went through it.
        /// </summary>
        public bool IsInTheWayOf(in FlatRay ray)
        {
            return Geometry.IsInTheWay(layers, bottom, top, ray.layers, ray.elevation, ray.elevation);
        }
    }

    /// <summary>
    /// Positions of the 8 agents of a leaf. A single cache line, as this is what queries spend their time reading.
    /// </summary>
    internal struct LeafPositions
    {
        public float4x2 x, y;

        /// <summary>
        /// Which of these positions are closer to a point than a limit, one bit each.
        /// </summary>
        /// <param name="distSq">How far each of them is, squared.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly int Within(float2 point, float limitSq, out float4x2 distSq)
        {
            float4x2 toX = x - point.x, toY = y - point.y;
            distSq = toX * toX + toY * toY;
            return bitmask(distSq.c0 < limitSq) | bitmask(distSq.c1 < limitSq) << 4;
        }
    }

    /// <summary>
    /// Copy of the agents as they are before a step, where agents close to each other are also close in memory.
    /// That order is what "index" refers to in here. The place of an agent in the arrays of the simulation is its "slot".
    /// </summary>
    internal struct AgentTree : IDisposable
    {

        NativeArray<int> m_order;
        NativeArray<ulong> m_sortBufferA;
        NativeArray<ulong> m_sortBufferB;
        NativeArray<int> m_slots;
        NativeArray<AgentBody> m_bodies;
        NativeArray<LeafPositions> m_leaves;
        NativeArray<Box4> m_nodes;

        /// <summary>
        /// What jobs use to look for agents.
        /// </summary>
        public struct View
        {
            [ReadOnly] public NativeArray<int> slots;
            [ReadOnly] public NativeArray<AgentBody> bodies;
            [ReadOnly] public NativeArray<LeafPositions> leaves;
            [ReadOnly] public NativeArray<Box4> nodes;

            public int count => slots.Length;
            public BoxTree tree => new BoxTree(nodes, count);

            /// <summary>
            /// The box around the agents of a leaf, as the tree has it: around their centers, or around their whole bodies.
            /// </summary>
            public readonly void GetLeafBounds(int leaf, out float2 low, out float2 high)
            {
                // The first nodes are the ones right above the leaves, four of them each.
                Box4 node = nodes[leaf / 4];
                int lane = leaf % 4;
                low = float2(node.minX[lane], node.minY[lane]);
                high = float2(node.maxX[lane], node.maxY[lane]);
            }
        }

        public View GetView(int count)
        {
            return new View
            {
                slots = m_slots.GetSubArray(0, count),
                bodies = m_bodies.GetSubArray(0, count),
                leaves = m_leaves.GetSubArray(0, 4 * BoxTree.BlockCount(count)),
                nodes = m_nodes.GetSubArray(0, BoxTree.NodeCount(count))
            };
        }

        /// <summary>
        /// Copy the agents. They are put in the order found by the last <see cref="ScheduleSort"/>: agents moved since,
        /// but what could be a problem after a while is hardly noticeable after a single step.
        /// </summary>
        /// <param name="newSlots">Slots to use from now on, if some agents were added or removed.</param>
        /// <param name="wholeBodies">
        /// Whether boxes should contain agents entirely, or only their center.
        /// The latter is all it takes to find neighbors, and gives smaller boxes.
        /// </param>
        public JobHandle Schedule(
            AxisPair plane,
            int count,
            NativeArray<int>? newSlots,
            NativeArray<float3> positions,
            NativeArray<float3> velocities,
            NativeArray<AgentSettings> settings,
            bool wholeBodies,
            JobHandle dependsOn)
        {

            EnsureCapacity(count);
            View view = GetView(count);

            var gather = new GatherJob
            {
                plane = plane,
                wholeBodies = wholeBodies,
                order = m_order.GetSubArray(0, count),
                positions = positions,
                velocities = velocities,
                settings = settings,
                slots = view.slots,
                bodies = view.bodies,
                leaves = view.leaves,
                nodes = view.nodes
            };

            if (newSlots.HasValue)
            {
                // There is no telling where the new ones are. Copy everyone once to be able to sort them.
                dependsOn = new CopyJob { from = newSlots.Value, to = gather.order }.Schedule(dependsOn);
                dependsOn = gather.Schedule(BoxTree.BlockCount(count), 8, dependsOn);
                dependsOn = ScheduleSort(count, dependsOn);
            }

            dependsOn = gather.Schedule(BoxTree.BlockCount(count), 8, dependsOn);
            return new UpperLevelsJob { count = count, nodes = view.nodes }.Schedule(dependsOn);

        }

        /// <summary>
        /// Find a better order for the next time. It only reads the copy, so agents can be moved in the meantime.
        /// </summary>
        public JobHandle ScheduleSort(int count, JobHandle dependsOn)
        {
            View view = GetView(count);
            return new SortJob
            {
                slots = view.slots,
                bodies = view.bodies,
                order = m_order.GetSubArray(0, count),
                bufferA = m_sortBufferA,
                bufferB = m_sortBufferB
            }.Schedule(dependsOn);
        }

        void EnsureCapacity(int count)
        {
            if (m_slots.IsCreated && m_slots.Length >= count) { return; }

            int capacity = ceilpow2(max(count, 2 * BoxTree.k_BlockSize));
            Dispose();
            m_order = new NativeArray<int>(capacity, Allocator.Persistent);
            m_sortBufferA = new NativeArray<ulong>(HilbertSort.BufferLength(capacity), Allocator.Persistent);
            m_sortBufferB = new NativeArray<ulong>(HilbertSort.BufferLength(capacity), Allocator.Persistent);
            m_slots = new NativeArray<int>(capacity, Allocator.Persistent);
            m_bodies = new NativeArray<AgentBody>(capacity, Allocator.Persistent);
            m_leaves = new NativeArray<LeafPositions>(4 * BoxTree.BlockCount(capacity), Allocator.Persistent);
            m_nodes = new NativeArray<Box4>(BoxTree.NodeCount(capacity), Allocator.Persistent);
        }

        public void Dispose()
        {
            if (!m_slots.IsCreated) { return; }
            m_order.Dispose();
            m_sortBufferA.Dispose();
            m_sortBufferB.Dispose();
            m_slots.Dispose();
            m_bodies.Dispose();
            m_leaves.Dispose();
            m_nodes.Dispose();
            this = default;
        }

        [BurstCompile]
        struct CopyJob : IJob
        {

            [ReadOnly] public NativeArray<int> from;
            [WriteOnly] public NativeArray<int> to;

            public void Execute() { to.CopyFrom(from); }

        }

        [BurstCompile]
        struct SortJob : IJob
        {

            [ReadOnly] public NativeArray<int> slots;
            [ReadOnly] public NativeArray<AgentBody> bodies;
            [WriteOnly] public NativeArray<int> order;
            public NativeArray<ulong> bufferA;
            public NativeArray<ulong> bufferB;

            struct Positions : IPoints
            {
                public NativeArray<AgentBody> bodies;
                public float2 this[int index] => bodies[index].position;
            }

            public void Execute()
            {
                int count = bodies.Length;
                var sort = new HilbertSort(count, bufferA, bufferB);
                var positions = new Positions { bodies = bodies };
                sort.Run(ref positions);
                for (int i = 0; i < count; i++) { order[i] = slots[sort[i]]; }
            }

        }

        /// <summary>
        /// Fill everything related to 32 agents, up to the node they are under.
        /// </summary>
        [BurstCompile]
        struct GatherJob : IJobParallelFor
        {

            public AxisPair plane;
            public bool wholeBodies;

            [ReadOnly] public NativeArray<int> order;
            [ReadOnly] public NativeArray<float3> positions;
            [ReadOnly] public NativeArray<float3> velocities;
            [ReadOnly] public NativeArray<AgentSettings> settings;

            [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<int> slots;
            [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<AgentBody> bodies;
            [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<LeafPositions> leaves;
            [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<Box4> nodes;

            public void Execute(int block)
            {
                int index = block * BoxTree.k_BlockSize;
                Box4 node = Box4.Empty;

                for (int lane = 0; lane < 4; lane++)
                {
                    var leaf = new LeafPositions { x = float4x2(Box4.k_Far), y = float4x2(Box4.k_Far) };
                    float2 low = Box4.k_Far, high = -Box4.k_Far;

                    for (int i = 0; i < BoxTree.k_LeafSize && index < order.Length; i++, index++)
                    {
                        int slot = order[index];
                        AgentSettings s = settings[slot];
                        float3 p = positions[slot];
                        float2 position = plane.Flatten(p);
                        float elevation = plane.Elevation(p);

                        slots[index] = slot;
                        bodies[index] = new AgentBody
                        {
                            position = position,
                            velocity = plane.Flatten(velocities[slot]),
                            radius = s.radius,
                            bottom = elevation,
                            top = elevation + s.height,
                            layers = s.collisionEnabled ? (uint)(s.layerOccupation & ORCALayer.ANY) : 0u
                        };

                        leaf.x[i / 4][i % 4] = position.x;
                        leaf.y[i / 4][i % 4] = position.y;

                        float extent = wholeBodies ? s.radius : 0f;
                        low = min(low, position - extent);
                        high = max(high, position + extent);
                    }

                    leaves[block * 4 + lane] = leaf;
                    node.Set(lane, low, high);
                }

                nodes[block] = node;
            }

        }

        [BurstCompile]
        struct UpperLevelsJob : IJob
        {

            public int count;
            public NativeArray<Box4> nodes;

            public void Execute() { new BoxTree(nodes, count).BuildUpperLevels(); }

        }

    }

}
