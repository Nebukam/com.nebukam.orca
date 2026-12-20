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
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine.TestTools.Constraints;
using static Unity.Mathematics.math;
using Is = UnityEngine.TestTools.Constraints.Is;

namespace Nebukam.ORCA.Tests
{

    public class AgentTests : SimulationTest
    {

        public AgentTests(AxisPair plane) : base(plane) { }

        #region Handles

        [Test]
        public void IdsAreValidUntilTheAgentIsRemoved()
        {
            AgentId a = Add(0f), b = Add(5f);
            Assert.That(simulation.agentCount, Is.EqualTo(2));
            Assert.That(simulation.Exists(a) && simulation.Exists(b));

            simulation.RemoveAgent(a);
            Assert.That(simulation.agentCount, Is.EqualTo(1));
            Assert.That(simulation.Exists(a), Is.False);
            Assert.That(simulation.Exists(b));
            Assert.Throws<ArgumentException>(() => simulation.GetPosition(a));
            Assert.Throws<ArgumentException>(() => simulation.RemoveAgent(a));
        }

        [Test]
        public void RecycledSlotsDontReviveOldIds()
        {
            AgentId old = Add(0f);
            simulation.SetVelocity(old, Lift(1f, 1f));
            simulation.RemoveAgent(old);

            AgentId recycled = simulation.AddAgent(Lift(3f, 0f));
            Assert.That(recycled.index, Is.EqualTo(old.index));
            Assert.That(recycled, Is.Not.EqualTo(old));
            Assert.That(simulation.Exists(old), Is.False);
            AreClose(0f, Velocity(recycled), 0f, "nothing left from the previous agent");
        }

        [Test]
        public void DefaultIdNeverExists()
        {
            Assert.That(simulation.Exists(default(AgentId)), Is.False);
            Add(0f);
            Assert.That(simulation.Exists(default(AgentId)), Is.False);
        }

        [Test]
        public void IndicesDontChangeWhenOthersAreRemoved()
        {
            var agents = new AgentId[200];
            for (int i = 0; i < agents.Length; i++) { agents[i] = Add(float2(i * 2f, 0f)); }
            for (int i = 0; i < agents.Length; i += 2) { simulation.RemoveAgent(agents[i]); }
            Run(2);
            for (int i = 1; i < agents.Length; i += 2)
            {
                AreClose(float2(i * 2f, 0f), Position(agents[i]));
                AreClose(float2(i * 2f, 0f), plane.Flatten(simulation.positions[agents[i].index]));
            }
        }

        #endregion

        #region Movement

        [Test]
        public void AloneAgentGoesWhereItWants()
        {
            AgentId agent = Add(float2(1f, 2f), float2(1.5f, -0.5f), Walker, 4f);
            Run(60);
            AreClose(float2(1f, 2f) + float2(1.5f, -0.5f), Position(agent), 1e-3f);
            AreClose(float2(1.5f, -0.5f), Velocity(agent));
            Assert.That(plane.Elevation(simulation.GetPosition(agent)), Is.EqualTo(4f), "elevation isn't modified");
        }

        [Test]
        public void MaxSpeedIsNeverExceeded()
        {
            AgentId agent = Add(0f, float2(30f, 40f));
            Run(1);
            AreClose(float2(0.6f, 0.8f) * Walker.maxSpeed, Velocity(agent));
        }

        [Test]
        public void EachStepLastsWhatItWasAskedTo()
        {
            // v1 was always using the duration of the previous step.
            AgentId agent = Add(0f, float2(1f, 0f));
            float expected = 0f;
            foreach (float deltaTime in new[] { 0.01f, 0.05f, 0.02f, 0.1f })
            {
                simulation.Run(deltaTime);
                expected += deltaTime;
                AreClose(float2(expected, 0f), Position(agent));
            }
        }

        [Test]
        public void NothingMovesWithoutTime()
        {
            AgentId a = Add(0f, float2(1f, 0f)), b = Add(float2(0.1f, 0f), float2(-1f, 0f)); // colliding
            for (int i = 0; i < 3; i++) { simulation.Run(0f); }
            AreClose(0f, Position(a), 0f);
            AreClose(float2(0.1f, 0f), Position(b), 0f);
        }

        [Test]
        public void TimeAddsUpWhileAStepIsRunning()
        {
            AgentId agent = Add(0f, float2(1f, 0f));
            simulation.Schedule(0.1f);
            simulation.Schedule(0.2f); // the first one isn't completed
            simulation.Schedule(0.3f);
            simulation.Complete();
            AreClose(float2(0.1f, 0f), Position(agent));

            simulation.Run(0f);
            AreClose(float2(0.6f, 0f), Position(agent));
        }

        [Test]
        public void TryCompleteTellsWhenThereAreNewResults()
        {
            Add(0f);
            Assert.That(simulation.TryComplete(), Is.False, "nothing was scheduled");
            JobHandle step = simulation.Schedule(k_DeltaTime);
            Assert.That(simulation.isRunning);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!simulation.TryComplete()) { Assert.That(watch.Elapsed.TotalSeconds, Is.LessThan(10.0)); }
            Assert.That(step.IsCompleted);
            Assert.That(simulation.isRunning, Is.False);
            Assert.That(simulation.TryComplete(), Is.False);
        }

        [Test]
        public void TeleportedAgentsStayWhereTheyWerePut()
        {
            // Including while a step is running: v1 overwrote it with the result of the step.
            AgentId agent = Add(0f, float2(1f, 0f));
            simulation.Schedule(k_DeltaTime);
            simulation.SetPosition(agent, Lift(50f, 50f));
            AreClose(50f, Position(agent), 0f);
            Run(1);
            AreClose(float2(50f + k_DeltaTime, 50f), Position(agent));
        }

        [Test]
        public void AgentsCanBeAddedAndRemovedWhileAStepIsRunning()
        {
            AgentId a = Add(0f, float2(1f, 0f)), b = Add(10f);
            simulation.Schedule(k_DeltaTime);
            AgentId c = Add(20f, float2(0f, 1f));
            simulation.Schedule(k_DeltaTime);
            simulation.RemoveAgent(b);
            Run(1);
            AreClose(float2(3f * k_DeltaTime, 0f), Position(a));
            AreClose(float2(20f, 20f + 2f * k_DeltaTime), Position(c));
        }

        #endregion

        #region Avoidance

        [Test]
        public void HeadOnAgentsPassEachOther()
        {
            AgentId a = Add(float2(-5f, 0f)), b = Add(float2(5f, 0.05f));
            Run(60 * 8, () =>
            {
                simulation.SetPrefVelocity(a, Lift(normalizesafe(float2(5f, 0f) - Position(a)) * 1.5f));
                simulation.SetPrefVelocity(b, Lift(normalizesafe(float2(-5f, 0f) - Position(b)) * 1.5f));
                Assert.That(distance(Position(a), Position(b)), Is.GreaterThan(0.99f));
            });
            AreClose(float2(5f, 0f), Position(a), 0.1f);
            AreClose(float2(-5f, 0f), Position(b), 0.1f);
        }

        [Test]
        public void CrowdsDontOverlap([Values(10, 100, 400)] int count)
        {
            // Everyone goes to the opposite side of a circle, through the same center.
            float radius = count * 1.5f / (2f * PI) + 2f;
            var agents = new AgentId[count];
            for (int i = 0; i < count; i++)
            {
                sincos(2f * PI * i / count + 0.001f * (i % 7), out float y, out float x);
                agents[i] = Add(float2(x, y) * radius);
            }

            float worst = float.MaxValue;
            Run(200, () =>
            {
                for (int i = 0; i < count; i++)
                {
                    sincos(2f * PI * i / count + PI, out float y, out float x);
                    simulation.SetPrefVelocity(agents[i], Lift(normalizesafe(float2(x, y) * radius - Position(agents[i])) * 2f));
                    for (int j = 0; j < i; j++) { worst = min(worst, distance(Position(agents[i]), Position(agents[j]))); }
                }
            });
            Assert.That(worst, Is.GreaterThan(0.9f), "diameter is 1, a bit of compression is expected in a dense crowd");
        }

        [Test]
        public void AgentsAtTheSameSpotMoveApart([Values(2, 3, 40)] int count)
        {
            var agents = new AgentId[count];
            for (int i = 0; i < count; i++) { agents[i] = Add(float2(7f, -3f)); }
            Run(300);
            for (int i = 0; i < count; i++)
            {
                Assert.That(all(isfinite(Position(agents[i]))));
                for (int j = 0; j < i; j++) { Assert.That(distance(Position(agents[i]), Position(agents[j])), Is.GreaterThan(0.9f)); }
            }
        }

        [Test]
        public void InvalidPreferredVelocityOnlyStopsThatAgent()
        {
            // What normalize() returns for an agent that is exactly on its goal.
            AgentId invalid = Add(0f, float2(float.NaN, 0f)), infinite = Add(float2(0f, 3f), float2(float.PositiveInfinity, 0f));
            AgentId neighbor = Add(float2(1.5f, 0f), float2(1f, 0f));
            Run(10);
            AreClose(0f, Position(invalid), 1e-2f);
            AreClose(float2(0f, 3f), Position(infinite), 1e-2f);
            AreClose(float2(1.5f + 10f * k_DeltaTime, 0f), Position(neighbor), 1e-2f);
        }

        #endregion

        #region Settings

        float2 VelocityNextTo(AgentSettings agent, AgentSettings other, float elevation = 0f)
        {
            AgentId a = Add(0f, float2(2f, 0f), agent);
            Add(float2(1.2f, 0.1f), float2(-2f, 0f), other, elevation);
            Run(1);
            return Velocity(a);
        }

        [Test]
        public void AgentsAvoidWhatIsInTheirWay()
        {
            Assert.That(distance(VelocityNextTo(Walker, Walker), float2(2f, 0f)), Is.GreaterThan(0.1f));
        }

        [Test]
        public void AgentsWithoutCollisionsAreIgnored()
        {
            AgentSettings other = Walker;
            other.collisionEnabled = false;
            AreClose(float2(2f, 0f), VelocityNextTo(Walker, other));
        }

        [Test]
        public void IgnoredLayersAreIgnored()
        {
            AgentSettings agent = Walker, other = Walker;
            agent.layerIgnore = ORCALayer.L2 | ORCALayer.L5;
            other.layerOccupation = ORCALayer.L2;
            AreClose(float2(2f, 0f), VelocityNextTo(agent, other));
        }

        [Test]
        public void AnyLayerThatIsNotIgnoredIsEnough()
        {
            AgentSettings agent = Walker, other = Walker;
            agent.layerIgnore = ORCALayer.L2;
            other.layerOccupation = ORCALayer.L2 | ORCALayer.L3;
            Assert.That(distance(VelocityNextTo(agent, other), float2(2f, 0f)), Is.GreaterThan(0.1f));
        }

        [Test]
        public void IgnoringAnyLayerIgnoresEveryone()
        {
            // Including the ones occupying more than the layers there are, which is what negating one gives.
            AgentSettings agent = Walker, other = Walker;
            agent.layerIgnore = ORCALayer.ANY;
            other.layerOccupation = ~ORCALayer.L1;
            AreClose(float2(2f, 0f), VelocityNextTo(agent, other));
        }

        [TestCase(1.1f, false)]
        [TestCase(0.9f, true)]
        [TestCase(-0.9f, true)]
        [TestCase(-1.1f, false)]
        public void OnlyAgentsAtTheSameHeightMatter(float elevation, bool isAvoided)
        {
            AgentSettings settings = Walker;
            settings.height = 1f;
            float2 velocity = VelocityNextTo(settings, settings, elevation);
            if (isAvoided) { Assert.That(distance(velocity, float2(2f, 0f)), Is.GreaterThan(0.1f)); }
            else { AreClose(float2(2f, 0f), velocity); }
        }

        [Test]
        public void AgentsThatDontNavigateAreAvoidedButNotMoved()
        {
            AgentSettings settings = Walker;
            settings.navigationEnabled = false;
            AgentId still = Add(float2(1.2f, 0.1f), float2(-2f, 0f), settings), walker = Add(0f, float2(2f, 0f));
            simulation.SetVelocity(still, Lift(0.5f, 0.25f));
            Run(1);
            AreClose(float2(1.2f, 0.1f), Position(still), 0f);
            AreClose(float2(0.5f, 0.25f), Velocity(still), 0f, "it is up to you");
            Assert.That(distance(Velocity(walker), float2(2f, 0f)), Is.GreaterThan(0.1f));
        }

        [Test]
        public void AgentsWithoutNeighborsStillMove()
        {
            AgentSettings settings = Walker;
            settings.maxNeighbors = 0;
            AreClose(float2(2f, 0f), VelocityNextTo(settings, Walker));
        }

        [Test]
        public void ChangedSettingsAreUsed()
        {
            AgentId agent = Add(0f, float2(2f, 0f));
            AgentSettings settings = simulation.GetSettings(agent);
            settings.maxSpeed = 0.5f;
            simulation.SetSettings(agent, settings);
            Run(1);
            AreClose(float2(0.5f, 0f), Velocity(agent));
        }

        #endregion

        #region Integration

        struct SteerJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float3> positions;
            public NativeArray<float3> prefVelocities;
            public void Execute(int index) { prefVelocities[index] = -positions[index]; }
        }

        struct SumJob : IJob
        {
            [ReadOnly] public NativeArray<float3> positions;
            public NativeReference<float3> sum;
            public void Execute() { for (int i = 0; i < positions.Length; i++) { sum.Value += positions[i]; } }
        }

        [Test]
        public void JobsCanBeChainedBeforeAndAfterAStep()
        {
            AgentId agent = Add(float2(2f, 0f));
            var sum = new NativeReference<float3>(Allocator.TempJob);
            for (int i = 0; i < 3; i++)
            {
                sum.Value = default;
                JobHandle steer = new SteerJob
                {
                    positions = simulation.positions,
                    prefVelocities = simulation.prefVelocities
                }.Schedule(simulation.positions.Length, 8);
                JobHandle step = simulation.Schedule(0.1f, steer);
                new SumJob { positions = simulation.positions, sum = sum }.Schedule(step).Complete();
                simulation.Complete();
                AreClose(Position(agent), plane.Flatten(sum.Value), 0f);
            }
            sum.Dispose();
            AreClose(float2(2f * pow(0.9f, 3f), 0f), Position(agent));
        }

        struct SlowSteerJob : IJob
        {
            public NativeArray<float3> prefVelocities;

            public void Execute()
            {
                System.Threading.Thread.Sleep(50);
                for (int i = 0; i < prefVelocities.Length; i++) { prefVelocities[i] = 1f; }
            }
        }

        [Test]
        public void JobsGivenWhileAStepIsRunningAreWaitedForToo()
        {
            AgentId agent = Add(0f);
            JobHandle step = simulation.Schedule(k_DeltaTime);
            JobHandle steer = new SlowSteerJob { prefVelocities = simulation.prefVelocities }.Schedule(step);
            simulation.Schedule(k_DeltaTime, steer); // the first one isn't completed: only the time is kept
            simulation.Complete();

            bool wasWaitedFor = steer.IsCompleted;
            steer.Complete();
            Assert.That(wasWaitedFor);
            AreClose(1f, plane.Flatten(simulation.GetPrefVelocity(agent)), 0f);
        }

        [Test]
        public void StepsDontAllocate()
        {
            for (int i = 0; i < 100; i++) { Add(float2(i % 10, i / 10) * 1.5f, float2(1f, 0f)); }
            Run(3);
            AgentId agent = Add(-5f);
            Run(3);
            float3 velocity = Lift(1f, 0f);
            Assert.That(() =>
            {
                simulation.SetPrefVelocity(agent, velocity);
                simulation.Schedule(k_DeltaTime);
                simulation.Complete();
                simulation.GetPosition(agent);
            }, Is.Not.AllocatingGCMemory());
        }

        [Test]
        public void SameScenesGiveTheSameResults()
        {
            float2[] Simulate()
            {
                var random = new Unity.Mathematics.Random(5);
                using var other = new ORCASimulation(plane);
                var agents = new AgentId[300];
                for (int i = 0; i < agents.Length; i++)
                {
                    agents[i] = other.AddAgent(Lift(random.NextFloat2(0f, 25f)), Walker);
                    other.SetPrefVelocity(agents[i], Lift(random.NextFloat2(-2f, 2f)));
                }
                for (int i = 0; i < 60; i++) { other.Run(k_DeltaTime); }
                return Array.ConvertAll(agents, a => plane.Flatten(other.GetPosition(a)));
            }
            CollectionAssert.AreEqual(Simulate(), Simulate());
        }

        [Test]
        public void DisposingWhileRunningIsFine()
        {
            for (int i = 0; i < 100; i++) { Add(float2(i, 0f)); }
            simulation.Schedule(k_DeltaTime);
            simulation.Dispose();
            simulation.Dispose();
            Assert.That(simulation.isDisposed);
            Assert.Throws<ObjectDisposedException>(() => simulation.Schedule(k_DeltaTime));
            Assert.Throws<ObjectDisposedException>(() => simulation.AddAgent(0f));
        }

        [Test]
        public void NothingIsLeftOnceDisposed()
        {
            AgentId agent = Add(0f);
            ObstacleId wall = simulation.AddObstacle(Lift(float2(-1f, 2f), float2(1f, 2f)));
            simulation.Dispose();

            Assert.That(simulation.Exists(agent), Is.False);
            Assert.That(simulation.Exists(wall), Is.False);
            Assert.That(simulation.agentCount, Is.Zero);
            Assert.That(simulation.obstacleCount, Is.Zero);
            Assert.Throws<ObjectDisposedException>(() => simulation.GetPosition(agent));
            Assert.Throws<ObjectDisposedException>(() => simulation.SetPrefVelocity(agent, 0f));
            Assert.Throws<ObjectDisposedException>(() => simulation.RemoveAgent(agent));
            Assert.Throws<ObjectDisposedException>(() => simulation.GetObstacleSettings(wall));
            Assert.Throws<ObjectDisposedException>(() => simulation.RemoveObstacle(wall));
            Assert.Throws<ObjectDisposedException>(() => simulation.positions.ToArray());
            Assert.Throws<ObjectDisposedException>(() => simulation.settings.ToArray());
        }

        #endregion

    }

}
