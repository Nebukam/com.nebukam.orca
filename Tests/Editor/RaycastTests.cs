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
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA.Tests
{

    public class RaycastTests : SimulationTest
    {

        public RaycastTests(AxisPair plane) : base(plane) { }

        ORCARaycast Ray(float2 origin, float2 direction, float distance = 100f, RaycastFilter filter = RaycastFilter.ANY)
        {
            return new ORCARaycast(Lift(origin, 0.2f), Lift(direction), distance, filter);
        }

        ORCARaycastHit[] Cast(params ORCARaycast[] rays)
        {
            using var input = new NativeArray<ORCARaycast>(rays, Allocator.TempJob);
            using var output = new NativeArray<ORCARaycastHit>(rays.Length, Allocator.TempJob);
            simulation.ScheduleRaycasts(input, output);
            simulation.Complete();
            return output.ToArray();
        }

        [Test]
        public void RaysHitTheFirstAgent()
        {
            Add(float2(10f, 0f));
            AgentId closest = Add(float2(5f, 0f));
            Add(float2(-2f, 0f)); // behind
            ORCARaycastHit hit = Cast(Ray(0f, float2(3f, 0f)))[0];
            Assert.That(hit.anyHit && hit.hitAgent && !hit.hitObstacle);
            Assert.That(hit.agent, Is.EqualTo(closest));
            AreClose(float2(4.5f, 0f), plane.Flatten(hit.agentPoint));
            Assert.That(plane.Elevation(hit.agentPoint), Is.EqualTo(0.2f));
        }

        [Test]
        public void RaysReportBothTheClosestAgentAndTheClosestObstacle()
        {
            AgentId agent = Add(float2(5f, 0f));
            ObstacleId wall = simulation.AddObstacle(Lift(float2(8f, -1f), float2(8f, 1f)));
            simulation.AddObstacle(Lift(float2(9f, -1f), float2(9f, 1f)), true);
            ORCARaycastHit hit = Cast(Ray(0f, float2(1f, 0f)))[0];
            Assert.That(hit.agent, Is.EqualTo(agent));
            Assert.That(hit.obstacle, Is.EqualTo(wall));
            AreClose(float2(8f, 0f), plane.Flatten(hit.obstaclePoint));
        }

        [Test]
        public void NothingIsHitPastTheDistance()
        {
            Add(float2(5f, 0f));
            simulation.AddObstacle(Lift(float2(4.5f, -1f), float2(4.5f, 1f)));
            Assert.That(Cast(Ray(0f, float2(1f, 0f), 4.4f))[0].anyHit, Is.False);
            ORCARaycastHit hit = Cast(Ray(0f, float2(1f, 0f), 4.6f))[0];
            Assert.That(hit.hitAgent && hit.hitObstacle);
        }

        [Test]
        public void FilterTellsWhatToHit()
        {
            Add(float2(5f, 0f));
            ObstacleId still = simulation.AddObstacle(Lift(float2(9f, -1f), float2(9f, 1f)));
            ObstacleId moving = simulation.AddObstacle(Lift(float2(8f, -1f), float2(8f, 1f)), true);
            ORCARaycastHit[] hits = Cast(
                Ray(0f, float2(1f, 0f), 100f, RaycastFilter.AGENTS),
                Ray(0f, float2(1f, 0f), 100f, RaycastFilter.OBSTACLE_STATIC),
                Ray(0f, float2(1f, 0f), 100f, RaycastFilter.OBSTACLE_DYNAMIC),
                Ray(0f, float2(1f, 0f), 100f, RaycastFilter.NONE));
            Assert.That(hits[0].hitAgent && !hits[0].hitObstacle);
            Assert.That(!hits[1].hitAgent && hits[1].obstacle == still);
            Assert.That(!hits[2].hitAgent && hits[2].obstacle == moving);
            Assert.That(hits[3].anyHit, Is.False);
        }

        [Test]
        public void IgnoredLayersAndOtherElevationsAreNotHit()
        {
            AgentSettings settings = Walker;
            settings.layerOccupation = ORCALayer.L4;
            Add(float2(5f, 0f), 0f, settings);
            ORCARaycast ray = Ray(0f, float2(1f, 0f));
            Assert.That(Cast(ray)[0].hitAgent);
            ray.layerIgnore = ORCALayer.L4;
            Assert.That(Cast(ray)[0].hitAgent, Is.False);
            ray.layerIgnore = ORCALayer.NONE;
            ray.origin = Lift(0f, Walker.height + 0.1f);
            Assert.That(Cast(ray)[0].hitAgent, Is.False);
        }

        [Test]
        public void RaysIgnoringAnyLayerGoThroughEverything()
        {
            AgentSettings agent = Walker;
            agent.layerOccupation = ~ORCALayer.L1;
            ObstacleSettings wall = ObstacleSettings.Default;
            wall.layerOccupation = ~ORCALayer.L1;
            Add(float2(5f, 0f), 0f, agent);
            simulation.AddObstacle(Lift(float2(8f, -1f), float2(8f, 1f)), wall);

            ORCARaycast ray = Ray(0f, float2(1f, 0f));
            ORCARaycastHit hit = Cast(ray)[0];
            Assert.That(hit.hitAgent && hit.hitObstacle);
            ray.layerIgnore = ORCALayer.ANY;
            Assert.That(Cast(ray)[0].anyHit, Is.False);
        }

        [Test]
        public void OneSidedRaysGoThroughBackFaces()
        {
            float2[] box = { float2(2f, -1f), float2(4f, -1f), float2(4f, 1f), float2(2f, 1f) };
            simulation.AddObstacle(Lift(box));
            ORCARaycast ray = Ray(float2(3f, 0f), float2(1f, 0f)); // from the inside
            Assert.That(Cast(ray)[0].hitObstacle, Is.False);
            ray.twoSided = true;
            AreClose(float2(4f, 0f), plane.Flatten(Cast(ray)[0].obstaclePoint));
            AreClose(float2(2f, 0f), plane.Flatten(Cast(Ray(0f, float2(1f, 0f)))[0].obstaclePoint));
        }

        [Test]
        public void OnlyTwoSidedRaysHitTheAgentTheyStartIn()
        {
            AgentId around = Add(0f), next = Add(float2(5f, 0f));
            ORCARaycast ray = Ray(float2(0.1f, 0f), float2(1f, 0f));
            Assert.That(Cast(ray)[0].agent, Is.EqualTo(next));
            ray.twoSided = true;
            ORCARaycastHit hit = Cast(ray)[0];
            Assert.That(hit.agent, Is.EqualTo(around));
            AreClose(float2(0.5f, 0f), plane.Flatten(hit.agentPoint));
        }

        [Test]
        public void RaysSeeAgentsAfterTheRunningStep()
        {
            AgentId agent = Add(0f, float2(2f, 0f));
            simulation.Schedule(1f); // the agent ends at (2, 0)
            ORCARaycastHit hit = Cast(Ray(float2(2f, -5f), float2(0f, 1f)))[0];
            Assert.That(hit.agent, Is.EqualTo(agent));
            AreClose(float2(2f, -0.5f), plane.Flatten(hit.agentPoint));
        }

        [Test]
        public void RaysCanBeCastBeforeAStep()
        {
            AgentId agent = Add(0f, float2(2f, 0f));
            using var rays = new NativeArray<ORCARaycast>(new[] { Ray(float2(0f, -5f), float2(0f, 1f)) }, Allocator.TempJob);
            using var hits = new NativeArray<ORCARaycastHit>(1, Allocator.TempJob);
            simulation.ScheduleRaycasts(rays, hits);
            simulation.Schedule(1f);
            simulation.Complete();
            Assert.That(hits[0].agent, Is.EqualTo(agent), "before it moved");
            AreClose(float2(2f, 0f), Position(agent), message: "and it did move");
        }

        [Test]
        public void EmptySimulationsAndInvalidRaysAreHarmless()
        {
            Assert.That(Cast(Ray(0f, float2(1f, 0f)))[0].anyHit, Is.False);
            Assert.That(Cast(), Is.Empty);
            Add(float2(1f, 0f));
            foreach (ORCARaycastHit hit in Cast(
                Ray(0f, 0f), Ray(0f, float2(float.NaN, 0f)), Ray(0f, float2(1f, 0f), -1f), Ray(0f, float2(1f, 0f), float.NaN), default))
            {
                Assert.That(hit.anyHit, Is.False);
            }
        }

        [Test]
        public void ThereHasToBeRoomForHits()
        {
            using var rays = new NativeArray<ORCARaycast>(2, Allocator.TempJob);
            using var hits = new NativeArray<ORCARaycastHit>(1, Allocator.TempJob);
            Assert.That(() => simulation.ScheduleRaycasts(rays, hits), Throws.ArgumentException);
        }

        [Test]
        public void ResultsAreTheSameAsTestingEverything([Values(1u, 2u)] uint seed)
        {

            // v1 returned the wrong agent as soon as there were more than 10 of them, and ignored the XZ plane.
            var random = new Unity.Mathematics.Random(seed);
            var agents = new List<(AgentId id, float2 position, float radius)>();
            var segments = new List<(ObstacleId id, float2 a, float2 b)>();

            for (int i = 0; i < 400; i++)
            {
                AgentSettings settings = Walker;
                settings.radius = random.NextFloat(0.1f, 1.5f);
                float2 p = random.NextFloat2(-50f, 50f);
                agents.Add((Add(p, 0f, settings), p, settings.radius));
            }
            for (int i = 0; i < 200; i++)
            {
                float2 a = random.NextFloat2(-50f, 50f), b = a + random.NextFloat2(-10f, 10f);
                segments.Add((simulation.AddObstacle(Lift(a, b), i % 3 == 0), a, b)); // works from both sides
            }

            var rays = new ORCARaycast[500];
            for (int i = 0; i < rays.Length; i++)
            {
                rays[i] = Ray(random.NextFloat2(-60f, 60f), random.NextFloat2Direction() * random.NextFloat(0.1f, 10f), random.NextFloat(1f, 80f));
            }

            ORCARaycastHit[] hits = Cast(rays);
            int agentHitCount = 0, obstacleHitCount = 0;

            for (int i = 0; i < rays.Length; i++)
            {

                float2 origin = plane.Flatten(rays[i].origin), direction = normalize(plane.Flatten(rays[i].direction));

                AgentId expectedAgent = default;
                float best = rays[i].distance;
                foreach ((AgentId id, float2 position, float radius) in agents)
                {
                    float along = dot(position - origin, direction), away = abs(Geometry.Det(direction, position - origin));
                    float entry = along - sqrt(max(0f, radius * radius - away * away));
                    if (away <= radius && entry >= 0f && entry < best) { (expectedAgent, best) = (id, entry); }
                }
                Assert.That(hits[i].agent, Is.EqualTo(expectedAgent), $"ray {i}");
                if (hits[i].hitAgent)
                {
                    AreClose(origin + direction * best, plane.Flatten(hits[i].agentPoint), 1e-2f);
                    agentHitCount++;
                }

                ObstacleId expectedObstacle = default;
                best = rays[i].distance;
                foreach ((ObstacleId id, float2 a, float2 b) in segments)
                {
                    float det = Geometry.Det(b - a, direction);
                    float along = Geometry.Det(b - a, a - origin) / det, t = Geometry.Det(direction, a - origin) / det;
                    if (t >= 0f && t <= 1f && along >= 0f && along < best) { (expectedObstacle, best) = (id, along); }
                }
                Assert.That(hits[i].obstacle, Is.EqualTo(expectedObstacle), $"ray {i}");
                if (hits[i].hitObstacle)
                {
                    AreClose(origin + direction * best, plane.Flatten(hits[i].obstaclePoint), 1e-2f);
                    obstacleHitCount++;
                }

            }

            Assert.That(min(agentHitCount, obstacleHitCount), Is.GreaterThan(50), "or this doesn't prove anything");

        }

    }

}
