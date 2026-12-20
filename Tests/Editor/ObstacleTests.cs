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
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA.Tests
{

    public class ObstacleTests : SimulationTest
    {

        public ObstacleTests(AxisPair plane) : base(plane) { }

        static float2[] Box(float2 center, float2 size, float angle = 0f)
        {
            float2x2 rotation = Unity.Mathematics.float2x2.Rotate(angle);
            float2 x = mul(rotation, float2(size.x * 0.5f, 0f)), y = mul(rotation, float2(0f, size.y * 0.5f));
            return new[] { center - x - y, center + x - y, center + x + y, center - x + y }; // counter-clockwise
        }

        static float Distance(float2[] points, float2 position, bool isClosed = true)
        {
            float best = float.MaxValue;
            for (int i = 0; i < (isClosed ? points.Length : points.Length - 1); i++)
            {
                best = min(best, sqrt(Geometry.DistanceSqToSegment(points[i], points[(i + 1) % points.Length], position)));
            }
            return best;
        }

        /// <summary>
        /// Walk straight from one point towards another for a while, and tell where it ended.
        /// It takes some time to reach a wall, as agents get slower the closer they are.
        /// </summary>
        float2 Walk(float2 from, float2 to, AgentSettings? settings = null, float seconds = 12f, Action<float2> afterEach = null)
        {
            AgentId agent = Add(from, normalize(to - from) * 2f, settings ?? Walker);
            Run((int)(seconds * 60f), () => afterEach?.Invoke(Position(agent)));
            float2 end = Position(agent);
            simulation.RemoveAgent(agent);
            return end;
        }

        #region Shapes

        [Test]
        public void TwoPointsBlockBothSides()
        {
            simulation.AddObstacle(Lift(float2(-20f, 0f), float2(20f, 0f)));
            Assert.That(Walk(float2(0f, -3f), float2(0f, 3f)).y, Is.EqualTo(-0.5f).Within(0.01f));
            Assert.That(Walk(float2(0f, 3f), float2(0f, -3f)).y, Is.EqualTo(0.5f).Within(0.01f));
        }

        [Test]
        public void PolygonsAreSolid()
        {
            float2[] box = Box(0f, float2(8f, 4f));
            simulation.AddObstacle(Lift(box));
            foreach (float2 from in new[] { float2(0.5f, -6f), float2(0.5f, 6f), float2(-8f, 0.5f), float2(8f, 0.5f) })
            {
                float2 end = Walk(from, from * 0.1f, afterEach: p => Assert.That(Distance(box, p), Is.GreaterThan(0.495f)));
                Assert.That(Distance(box, end), Is.EqualTo(0.5f).Within(0.02f), $"coming from {from}");
            }
        }

        [Test]
        public void ClockwisePolygonsKeepAgentsInside()
        {
            float2[] room = Box(0f, 10f);
            Array.Reverse(room);
            simulation.AddObstacle(Lift(room));
            foreach (float2 to in new[] { float2(1f, 20f), float2(20f, 1f), float2(-20f, 3f), float2(2f, -20f) })
            {
                Assert.That(cmax(abs(Walk(0f, to))), Is.EqualTo(4.5f).Within(0.02f), $"going to {to}");
            }
        }

        [Test]
        public void ClosingPointIsOptional()
        {
            // v1 closed polygons by itself, then linked that point to the first one: a segment without any direction.
            foreach (bool isClosed in new[] { true, false })
            {
                var points = new List<float2>(Box(0f, 4f));
                if (isClosed) { points.Add(points[0]); }
                points.Insert(2, points[1]);
                ObstacleId obstacle = simulation.AddObstacle(Lift(points.ToArray()));
                // Along a diagonal, right on the corner where the polygon starts and ends.
                float2 end = Walk(-6f, 0f, afterEach: p => Assert.That(all(isfinite(p)) && Distance(Box(0f, 4f), p) > 0.495f));
                Assert.That(Distance(Box(0f, 4f), end), Is.LessThan(0.6f));
                simulation.RemoveObstacle(obstacle);
            }
        }

        [Test]
        public void PathsAreOpenAndOnlyBlockOneSide()
        {
            ObstacleSettings settings = ObstacleSettings.Default;
            settings.edge = true;
            // Three sides of a square. v1 added the fourth one.
            simulation.AddObstacle(Lift(float2(3f, 3f), float2(3f, -3f), float2(-3f, -3f), float2(-3f, 3f)), settings);

            Assert.That(Walk(float2(0f, 8f), float2(0f, -8f)).y, Is.EqualTo(-2.5f).Within(0.02f), "through the open side, then from the right");
            Assert.That(Walk(float2(0f, -8f), float2(0f, 8f)).y, Is.GreaterThan(1f), "from the left");
        }

        [Test]
        public void EndsOfPathsAreAvoided()
        {
            ObstacleSettings settings = ObstacleSettings.Default;
            settings.edge = true;
            float2[] path = { float2(0f, 0f), float2(10f, 0f) };
            simulation.AddObstacle(Lift(path), settings);
            foreach (float x in new[] { -0.2f, 10.2f })
            {
                // Just enough in the way to have to go around it.
                float2 end = Walk(float2(x, -5f), float2(x, 5f), afterEach: p =>
                {
                    if (p.y < 0f) { Assert.That(Distance(path, p, false), Is.GreaterThan(0.495f)); }
                });
                Assert.That(end.y, Is.GreaterThan(1f));
            }
        }

        [Test]
        public void LongSegmentsDontNeedToBeSplit()
        {
            // v1 was only looking at where segments start, and missed the ones starting too far.
            simulation.AddObstacle(Lift(float2(-5000f, 0f), float2(5000f, 0f)));
            for (int i = 0; i < 100; i++) { simulation.AddObstacle(Lift(Box(float2(i * 7f, 50f), 1f))); }
            Assert.That(Walk(float2(3f, -3f), float2(3f, 3f)).y, Is.EqualTo(-0.5f).Within(0.01f));
        }

        [Test]
        public void ThicknessAddsUpToTheRadius()
        {
            ObstacleSettings settings = ObstacleSettings.Default;
            settings.thickness = 1f;
            simulation.AddObstacle(Lift(float2(-20f, 0f), float2(20f, 0f)), settings);
            Assert.That(Walk(float2(0f, -5f), float2(0f, 5f)).y, Is.EqualTo(-1.5f).Within(0.01f));
        }

        [Test]
        public void DegenerateObstaclesAreHarmless()
        {
            simulation.AddObstacle(Lift());
            simulation.AddObstacle(new[] { Lift(0f, 2f) });
            simulation.AddObstacle(Lift(float2(0f, 2f), float2(0f, 2f), float2(0f, 2f)));
            Assert.That(Walk(0f, float2(0f, 5f), seconds: 2f).y, Is.EqualTo(4f).Within(0.01f));
        }

        #endregion

        #region Changes

        [Test]
        public void AgentsSeeObstaclesWhereTheyAreNow([Values] bool isDynamic)
        {
            // https://github.com/Nebukam/com.nebukam.orca/issues/12
            ObstacleId wall = simulation.AddObstacle(Lift(float2(-20f, 0f), float2(20f, 0f)), isDynamic);
            Assert.That(Walk(float2(0f, -5f), float2(0f, 5f)).y, Is.EqualTo(-0.5f).Within(0.01f));

            simulation.SetObstaclePoints(wall, Lift(float2(-20f, 3f), float2(20f, 3f)));
            Assert.That(Walk(float2(0f, -5f), float2(0f, 5f)).y, Is.EqualTo(2.5f).Within(0.01f));

            simulation.SetObstaclePoints(wall, Lift(Box(0f, float2(20f, 2f))));
            Assert.That(Walk(float2(0f, -5f), float2(0f, 5f)).y, Is.EqualTo(-1.5f).Within(0.01f), "with more points than before");
        }

        [Test]
        public void ObstaclesCanBeMovedWhileAStepIsRunning()
        {
            ObstacleId wall = simulation.AddObstacle(Lift(float2(-20f, 0f), float2(20f, 0f)), true);
            AgentId agent = Add(float2(0f, -5f), float2(0f, 2f));
            for (int i = 0; i < 12 * 60; i++)
            {
                simulation.Schedule(k_DeltaTime);
                simulation.SetObstaclePoints(wall, Lift(float2(-20f, 2f), float2(20f, 2f)));
            }
            simulation.Complete();
            Assert.That(Position(agent).y, Is.EqualTo(1.5f).Within(0.01f));
        }

        [Test]
        public void RemovedObstaclesAreGone([Values] bool isDynamic)
        {
            float2[] wall = { float2(-20f, 0f), float2(20f, 0f) };
            ObstacleId obstacle = simulation.AddObstacle(Lift(wall), isDynamic);
            Walk(float2(0f, -3f), float2(0f, 3f), seconds: 0.1f);
            simulation.RemoveObstacle(obstacle);

            Assert.That(simulation.obstacleCount, Is.EqualTo(0));
            Assert.That(simulation.Exists(obstacle), Is.False);
            Assert.Throws<ArgumentException>(() => simulation.SetObstaclePoints(obstacle, Lift(wall)));
            Assert.That(Walk(float2(0f, -3f), float2(0f, 3f)).y, Is.GreaterThan(3f));

            ObstacleId recycled = simulation.AddObstacle(Lift(wall), !isDynamic);
            Assert.That(simulation.Exists(recycled));
            Assert.That(simulation.Exists(obstacle), Is.False);
            Assert.That(Walk(float2(0f, -3f), float2(0f, 3f)).y, Is.LessThan(0f));
        }

        [Test]
        public void SettingsCanBeChanged()
        {
            ObstacleId wall = simulation.AddObstacle(Lift(float2(-20f, 0f), float2(20f, 0f)));
            float2 from = float2(0f, -3f), to = float2(0f, 3f);
            Assert.That(Walk(from, to).y, Is.LessThan(0f));

            ObstacleSettings settings = ObstacleSettings.Default;
            settings.collisionEnabled = false;
            simulation.SetObstacleSettings(wall, settings);
            Assert.That(Walk(from, to).y, Is.GreaterThan(3f), "disabled");

            settings = ObstacleSettings.Default;
            settings.baseline = 2f;
            simulation.SetObstacleSettings(wall, settings);
            Assert.That(Walk(from, to).y, Is.GreaterThan(3f), "above agents");

            settings = ObstacleSettings.Default;
            settings.layerOccupation = ORCALayer.L3;
            simulation.SetObstacleSettings(wall, settings);
            AgentSettings agent = Walker;
            Assert.That(Walk(from, to, agent).y, Is.LessThan(0f));
            agent.layerIgnore = ORCALayer.L3;
            Assert.That(Walk(from, to, agent).y, Is.GreaterThan(3f), "on an ignored layer");

            settings.layerOccupation = ~ORCALayer.L1;
            simulation.SetObstacleSettings(wall, settings);
            agent.layerIgnore = ORCALayer.ANY;
            Assert.That(Walk(from, to, agent).y, Is.GreaterThan(3f), "every layer is ignored, there is none besides them");
        }

        #endregion

        [Test]
        public void CrowdsNeverEnterObstacles([Values(1u, 2u, 3u)] uint seed)
        {
            var random = new Unity.Mathematics.Random(seed);
            const float side = 40f;

            var boxes = new List<float2[]>();
            for (int i = 0; i < 40; i++)
            {
                boxes.Add(Box(random.NextFloat2(0f, side), random.NextFloat2(0.5f, 5f), random.NextFloat(2f * PI)));
                simulation.AddObstacle(Lift(boxes[i]), i % 4 == 0);
            }

            bool IsInside(float2[] box, float2 p)
            {
                for (int i = 0; i < 4; i++) { if (Geometry.LeftOf(box[i], box[(i + 1) % 4], p) < 0f) { return false; } }
                return true;
            }

            var agents = new List<AgentId>();
            for (int i = 0; i < 300; i++)
            {
                float2 p = random.NextFloat2(0f, side);
                if (boxes.TrueForAll(b => !IsInside(b, p) && Distance(b, p) > 0.51f)) { agents.Add(Add(p, random.NextFloat2Direction() * 2f)); }
            }
            Assert.That(agents.Count, Is.GreaterThan(80));

            float worst = float.MaxValue;
            Run(400, () =>
            {
                foreach (AgentId agent in agents)
                {
                    float2 p = Position(agent);
                    foreach (float2[] box in boxes) { worst = min(worst, IsInside(box, p) ? -Distance(box, p) : Distance(box, p)); }
                }
            });
            Assert.That(worst, Is.GreaterThan(0.49f), "agents have a radius of 0.5");
        }

    }

}
