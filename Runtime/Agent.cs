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

namespace Nebukam.ORCA
{

    /// <summary>
    /// Handle to an agent, valid until that agent is removed.
    /// The default value never refers to an agent.
    /// </summary>
    public readonly struct AgentId : IEquatable<AgentId>
    {

        /// <summary>
        /// Where this agent is in the bulk arrays of the simulation, e.g <see cref="ORCASimulation.positions"/>.
        /// It doesn't change for as long as the agent exists, whatever happens to the others.
        /// </summary>
        public readonly int index;
        internal readonly int version;

        internal AgentId(int index, int version)
        {
            this.index = index;
            this.version = version;
        }

        public bool Equals(AgentId other) { return index == other.index && version == other.version; }
        public override bool Equals(object obj) { return obj is AgentId other && Equals(other); }
        public override int GetHashCode() { return unchecked(index * 397 ^ version); }
        public override string ToString() { return version == 0 ? "Agent(none)" : $"Agent({index}:{version})"; }

        public static bool operator ==(AgentId a, AgentId b) { return a.Equals(b); }
        public static bool operator !=(AgentId a, AgentId b) { return !a.Equals(b); }

    }

    /// <summary>
    /// How an agent occupies space and avoids others. Start from <see cref="Default"/> rather than from an empty one.
    /// </summary>
    [Serializable]
    public struct AgentSettings
    {

        /// <summary>
        /// Radius of the agent when resolving agent-agent collisions.
        /// </summary>
        public float radius;
        /// <summary>
        /// Radius of the agent when resolving agent-obstacle collisions.
        /// </summary>
        public float radiusObst;
        /// <summary>
        /// Height of the agent, starting from its elevation.
        /// </summary>
        public float height;
        /// <summary>
        /// Maximum allowed speed of the agent.
        /// Leave some room above its preferred speed: a slight boost in velocity helps solving deadlocks.
        /// </summary>
        public float maxSpeed;

        /// <summary>
        /// Maximum number of neighbors this agent accounts for, closest first.
        /// </summary>
        public int maxNeighbors;
        /// <summary>
        /// How far this agent looks for others to avoid, starting from its edge: the ones it considers
        /// have their center within <see cref="radius"/> + neighborDist of its own.
        /// </summary>
        public float neighborDist;

        /// <summary>
        /// How long in advance, in seconds, this agent reacts to other agents.
        /// Higher values give smoother but more timid agents. Should be > 0.
        /// </summary>
        public float timeHorizon;
        /// <summary>
        /// How long in advance, in seconds, this agent reacts to obstacles. Should be > 0.
        /// </summary>
        public float timeHorizonObst;

        /// <summary>
        /// Layers on which this agent is physically present, and thus affects the navigation of other agents.
        /// </summary>
        public ORCALayer layerOccupation;
        /// <summary>
        /// Layers this agent ignores.
        /// </summary>
        public ORCALayer layerIgnore;

        /// <summary>
        /// Whether the simulation moves this agent. When false its position and velocity are yours to update,
        /// and others still avoid it.
        /// </summary>
        public bool navigationEnabled;
        /// <summary>
        /// Whether other agents and raycasts see this agent at all. Has precedence over layers.
        /// </summary>
        public bool collisionEnabled;

        public static AgentSettings Default => new AgentSettings
        {
            radius = 0.5f,
            radiusObst = 0.5f,
            height = 0.5f,
            maxSpeed = 20f,
            maxNeighbors = 15,
            neighborDist = 20f,
            timeHorizon = 15f,
            timeHorizonObst = 1.2f,
            layerOccupation = ORCALayer.ANY,
            layerIgnore = ORCALayer.NONE,
            navigationEnabled = true,
            collisionEnabled = true
        };

    }

}
