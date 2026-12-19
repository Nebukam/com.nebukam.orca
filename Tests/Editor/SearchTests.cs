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

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA.Tests
{

    /// <summary>
    /// Whatever shortcuts are taken to find what is around an agent, the result has to be the same as looking at everything.
    /// </summary>
    public class SearchTests
    {

        static NativeArray<int> Slots(int count)
        {
            return new NativeArray<int>(Enumerable.Range(0, count).ToArray(), Allocator.TempJob);
        }

        struct EverythingQuery : IBoxQuery
        {
            public List<int> leaves;
            public float limit => 1f;
            public float4 Cost(in Box4 boxes) { return boxes.DistanceSq(0f, 0f); }
            public void Visit(int leaf) { leaves.Add(leaf); }
        }

        [Test]
        public void TreesHoldEveryItemOnce([Values(0, 1, 7, 8, 9, 31, 32, 33, 128, 129, 1000, 5000)] int count)
        {

            // All of them at the same spot: the tree of v1 would be as deep as there are agents.
            using NativeArray<int> slots = Slots(count);
            using var positions = new NativeArray<float3>(count, Allocator.TempJob);
            using var velocities = new NativeArray<float3>(count, Allocator.TempJob);
            using var settings = new NativeArray<AgentSettings>(count, Allocator.TempJob);

            var tree = new AgentTree();
            try
            {
                tree.Schedule(AxisPair.XY, count, slots, positions, velocities, settings, false, default).Complete();
                AgentTree.View view = tree.GetView(count);
                CollectionAssert.AreEquivalent(Enumerable.Range(0, count), view.slots.ToArray());

                var query = new EverythingQuery { leaves = new List<int>() };
                view.tree.Run(ref query);
                CollectionAssert.AreEquivalent(Enumerable.Range(0, (count + BoxTree.k_LeafSize - 1) / BoxTree.k_LeafSize), query.leaves);
            }
            finally { tree.Dispose(); }

        }

        [Test]
        public void NeighborsAreAlwaysTheClosestOnes([Values(1u, 2u, 3u)] uint seed)
        {

            const int capacity = 600;
            var random = new Unity.Mathematics.Random(seed);

            var positions = new NativeArray<float3>(capacity, Allocator.TempJob);
            var velocities = new NativeArray<float3>(capacity, Allocator.TempJob);
            var settings = new NativeArray<AgentSettings>(capacity, Allocator.TempJob);
            var reaches = new NativeArray<float>(capacity, Allocator.TempJob);
            var tree = new AgentTree();

            try
            {

                for (int i = 0; i < capacity; i++)
                {
                    // Two groups, and a few lost ones very far from them.
                    float2 group = i % 2 * 80f, lost = i % 97 == 0 ? random.NextFloat2(-5000f, 5000f) : float2(0f);
                    positions[i] = float3(random.NextFloat2(-15f, 15f) + group + lost, random.NextFloat(0f, 2f));

                    AgentSettings agent = AgentSettings.Default;
                    agent.radius = random.NextFloat(0.2f, 1f);
                    agent.maxSpeed = random.NextFloat(0f, 10f);
                    agent.maxNeighbors = i % 5 == 0 ? random.NextInt(0, 80) : random.NextInt(1, 20);
                    agent.neighborDist = i % 7 == 0 ? 1000f : random.NextFloat(0.5f, 15f);
                    agent.layerOccupation = i % 6 == 0 ? ORCALayer.L1 : ORCALayer.ANY;
                    agent.layerIgnore = i % 4 == 0 ? ORCALayer.L1 : ORCALayer.NONE;
                    agent.collisionEnabled = i % 11 != 0;
                    settings[i] = agent;
                }

                int expectedByTheSearch = 0, total = 0;
                for (int step = 0; step < 12; step++)
                {

                    // Agents move, some of them are teleported, others come and go.
                    for (int i = 0; i < capacity && step > 0; i++)
                    {
                        float3 position = positions[i];
                        position.xy = random.NextInt(50) == 0
                            ? random.NextFloat2(-15f, 15f)
                            : position.xy + random.NextFloat2Direction() * settings[i].maxSpeed / 60f;
                        positions[i] = position;
                    }

                    int count = step < 4 ? 500 : step < 8 ? 600 : 450;
                    using NativeArray<int> slots = Slots(count);
                    NativeArray<int>? newSlots = step % 4 == 0 ? slots : (NativeArray<int>?)null;
                    tree.ScheduleSort(count, tree.Schedule(
                        AxisPair.XY, count, newSlots, positions, velocities, settings, false, default)).Complete();

                    AgentTree.View view = tree.GetView(count);
                    AgentBody[] bodies = view.bodies.ToArray();
                    var search = new NeighborSearch(view, reaches, 1f / 60f);

                    for (int index = 0; index < count; index++)
                    {

                        if (index % BoxTree.k_LeafSize == 0) { search.MoveTo(index / BoxTree.k_LeafSize, settings); }

                        AgentBody body = bodies[index];
                        AgentSettings agent = settings[view.slots[index]];
                        total++;
                        if (reaches[view.slots[index]] > 0f) { expectedByTheSearch++; }
                        search.Run(index, body, agent);

                        float rangeSq = (agent.radius + agent.neighborDist) * (agent.radius + agent.neighborDist);
                        var expected = new List<float>();
                        for (int i = 0; i < count; i++)
                        {
                            float distanceSq = distancesq(bodies[i].position, body.position);
                            if (i != index && distanceSq < rangeSq && bodies[i].IsInTheWayOf(body, ~(uint)agent.layerIgnore)) { expected.Add(distanceSq); }
                        }
                        expected.Sort();
                        if (expected.Count > agent.maxNeighbors) { expected.RemoveRange(agent.maxNeighbors, expected.Count - agent.maxNeighbors); }

                        Assert.That(search.neighbors.Length, Is.EqualTo(expected.Count), $"step {step}, agent {index}");
                        for (int i = 0; i < expected.Count; i++)
                        {
                            float distanceSq = distancesq(bodies[search.neighbors[i]].position, body.position);
                            Assert.That(distanceSq, Is.EqualTo(expected[i]), $"step {step}, agent {index}, neighbor {i}");
                        }

                    }

                }
                Assert.That(expectedByTheSearch, Is.GreaterThan(total / 2), "or the shortcut is hardly tested");

            }
            finally
            {
                positions.Dispose();
                velocities.Dispose();
                settings.Dispose();
                reaches.Dispose();
                tree.Dispose();
            }

        }

        [Test]
        public void ObstaclesAroundAreAllFound([Values(1u, 2u, 3u)] uint seed)
        {

            const int agentCount = 200, wallCount = 300;
            var random = new Unity.Mathematics.Random(seed);

            var walls = new NativeArray<ObstacleSlot>(wallCount, Allocator.TempJob);
            NativeArray<int> slots = Slots(agentCount);
            var positions = new NativeArray<float3>(agentCount, Allocator.TempJob);
            var velocities = new NativeArray<float3>(agentCount, Allocator.TempJob);
            var settings = new NativeArray<AgentSettings>(agentCount, Allocator.TempJob);
            var tree = new AgentTree();
            var staticTree = new ObstacleTree(false) { isDirty = true };
            var dynamicTree = new ObstacleTree(true) { isDirty = true };

            try
            {

                for (int i = 0; i < wallCount; i++)
                {
                    ObstacleSettings wall = ObstacleSettings.Default;
                    wall.edge = true;
                    wall.thickness = i % 7 * 0.2f;
                    wall.layerOccupation = i % 5 == 0 ? ORCALayer.L1 : ORCALayer.ANY;

                    var points = new UnsafeList<float2>(2, Allocator.Persistent);
                    points.Add(random.NextFloat2(-60f, 60f));
                    points.Add(points[0] + random.NextFloat2(-8f, 8f) * (i % 20 == 0 ? 20f : 1f));
                    walls[i] = new ObstacleSlot { version = 1, isDynamic = i % 3 == 0, settings = wall, points = points };
                }

                for (int i = 0; i < agentCount; i++)
                {
                    float2 lost = i % 50 == 0 ? random.NextFloat2(-900f, 900f) : float2(0f);
                    positions[i] = float3(random.NextFloat2(-40f, 40f) + lost, 0f);
                    AgentSettings agent = AgentSettings.Default;
                    agent.maxSpeed = random.NextFloat(0f, 8f);
                    agent.layerIgnore = i % 4 == 0 ? ORCALayer.L1 : ORCALayer.NONE;
                    settings[i] = agent;
                }

                staticTree.Schedule(walls, default).Complete();
                dynamicTree.Schedule(walls, default).Complete();
                tree.Schedule(AxisPair.XY, agentCount, slots, positions, velocities, settings, false, default).Complete();

                AgentTree.View view = tree.GetView(agentCount);
                var search = new ObstacleSearch(view, staticTree.currentView, dynamicTree.currentView);
                int found = 0;

                for (int index = 0; index < agentCount; index++)
                {

                    if (index % BoxTree.k_LeafSize == 0) { search.MoveTo(index / BoxTree.k_LeafSize, settings); }

                    AgentBody body = view.bodies[index];
                    AgentSettings agent = settings[view.slots[index]];
                    search.Run(body, agent);

                    var expected = new List<int>();
                    for (int i = 0; i < wallCount; i++)
                    {
                        float2 a = walls[i].points[0], b = walls[i].points[1];
                        float range = agent.timeHorizonObst * agent.maxSpeed + agent.radiusObst + walls[i].settings.thickness;
                        if (((uint)walls[i].settings.layerOccupation & ~(uint)agent.layerIgnore) != 0
                            && Geometry.LeftOf(a, b, body.position) < 0f
                            && Geometry.DistanceSqToSegment(a, b, body.position) < range * range) { expected.Add(i); }
                    }

                    var actual = new List<int>();
                    float last = 0f;
                    for (int i = 0; i < search.count; i++)
                    {
                        ObstacleSegment segment = search[i];
                        float distanceSq = Geometry.DistanceSqToSegment(segment.a, segment.b, body.position);
                        Assert.That(distanceSq, Is.GreaterThanOrEqualTo(last), "closest first");
                        last = distanceSq;
                        actual.Add(segment.slot);
                    }

                    CollectionAssert.AreEquivalent(expected, actual, $"agent {index}");
                    found += actual.Count;

                }
                Assert.That(found, Is.GreaterThan(agentCount), "or this doesn't prove anything");

            }
            finally
            {
                for (int i = 0; i < wallCount; i++) { walls[i].points.Dispose(); }
                walls.Dispose();
                slots.Dispose();
                positions.Dispose();
                velocities.Dispose();
                settings.Dispose();
                tree.Dispose();
                staticTree.Dispose();
                dynamicTree.Dispose();
            }

        }

    }

}
