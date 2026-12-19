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
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace Nebukam.ORCA.Tests
{

    /// <summary>
    /// A simulation disposed after each test, on both planes. Tests describe everything on a flat plane.
    /// </summary>
    [TestFixture(AxisPair.XY)]
    [TestFixture(AxisPair.XZ)]
    public abstract class SimulationTest
    {

        protected const float k_DeltaTime = 1f / 60f;

        protected readonly AxisPair plane;
        protected ORCASimulation simulation;

        protected SimulationTest(AxisPair plane) { this.plane = plane; }

        [SetUp]
        public void CreateSimulation() { simulation = new ORCASimulation(plane); }

        [TearDown]
        public void DisposeSimulation() { simulation.Dispose(); }

        protected float3 Lift(float x, float y, float elevation = 0f) { return plane.Lift(float2(x, y), elevation); }
        protected float3 Lift(float2 v, float elevation = 0f) { return plane.Lift(v, elevation); }
        protected float3[] Lift(params float2[] points) { return Array.ConvertAll(points, p => Lift(p)); }

        protected float2 Position(AgentId agent) { return plane.Flatten(simulation.GetPosition(agent)); }
        protected float2 Velocity(AgentId agent) { return plane.Flatten(simulation.GetVelocity(agent)); }

        /// <summary>
        /// Reasonable values for agents walking at about 2 units per second.
        /// </summary>
        protected static AgentSettings Walker
        {
            get
            {
                AgentSettings settings = AgentSettings.Default;
                settings.maxSpeed = 3f;
                settings.neighborDist = 10f;
                settings.timeHorizon = 2f;
                return settings;
            }
        }

        protected AgentId Add(float2 position, float2 prefVelocity, AgentSettings settings, float elevation = 0f)
        {
            AgentId agent = simulation.AddAgent(Lift(position, elevation), settings);
            simulation.SetPrefVelocity(agent, Lift(prefVelocity));
            return agent;
        }

        protected AgentId Add(float2 position, float2 prefVelocity = default) { return Add(position, prefVelocity, Walker); }

        protected void Run(int steps, Action afterEach = null)
        {
            for (int i = 0; i < steps; i++)
            {
                simulation.Run(k_DeltaTime);
                afterEach?.Invoke();
            }
        }

        protected static void AreClose(float2 expected, float2 actual, float tolerance = 1e-4f, string message = null)
        {
            // Not Is.LessThan() : NUnit considers that NaN is less than anything.
            Assert.That(distance(expected, actual) <= tolerance, $"{message} expected {expected}, got {actual}");
        }

    }

}
