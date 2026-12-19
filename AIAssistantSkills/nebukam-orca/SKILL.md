---
name: nebukam-orca
description: Local collision avoidance for crowds in Unity with N:ORCA (package com.nebukam.orca, namespace Nebukam.ORCA, class ORCASimulation). Use when writing, reviewing or debugging code that uses this package, or when many characters, units, enemies or boids have to move without bumping into each other nor into walls, in 2D or 3D, in a project that has it installed.
---

# N:ORCA

Each agent tells which velocity it would like to have, and the simulation moves it at the closest one that doesn't end up in a collision. There is a single object to deal with, `ORCASimulation`, without any component, collider nor physics.

It only takes care of what is right in front of agents: it isn't pathfinding. When there are walls to go around, get a path from a NavMesh, A* or a flow field, and aim at its next corner.

## Read the installed version first

The source has the last word, over this page as well as over anything you remember about this package. It is on disk in `Library/PackageCache/com.nebukam.orca@<hash>/`, unless `Packages/packages-lock.json` says otherwise. Searches usually skip that folder, as it is git-ignored: open files by their path.

In there:
- `Runtime/ORCASimulation*.cs`, `Agent.cs`, `Obstacle.cs` and `Raycast.cs` are the whole API, documented.
- `Samples~/` has a script for each use. Start from the closest one:

| What for | Script |
| :--- | :--- |
| GameObjects moved from `Update`, up to a few hundred | `GettingStarted/ORCAGettingStarted.cs` |
| 2D | `Ring/ORCARing.cs` |
| Doors, vehicles, limits of an area | `MovingObstacles/ORCAMovingObstacles.cs` |
| What an agent sees | `Raycasts/ORCAVision.cs` |
| Thousands of agents, from jobs | `Crowd/ORCACrowd.cs` |

## The loop

One simulation for everyone who has to avoid each other, not one per character:

```csharp
using Nebukam.ORCA;
using UnityEngine;

public class Crowd : MonoBehaviour
{
    public Transform[] characters;
    public Transform target;
    public float speed = 3f;

    ORCASimulation m_simulation;
    AgentId[] m_agents;

    void OnEnable()
    {
        m_simulation = new ORCASimulation(AxisPair.XZ); // 2D is XY, the default

        AgentSettings settings = AgentSettings.Default;
        settings.radius = settings.radiusObst = 0.4f;
        settings.height = 1.8f;
        settings.maxSpeed = 1.5f * speed;
        settings.maxNeighbors = 10;
        settings.timeHorizon = 2f;
        settings.neighborDist = 2f * speed * settings.timeHorizon;

        m_agents = System.Array.ConvertAll(characters, c => m_simulation.AddAgent(c.position, settings));
    }

    void Update()
    {
        m_simulation.Complete(); // the step started during the previous frame

        // Everything that has to do with the simulation goes here, between Complete and Schedule.
        for (int i = 0; i < m_agents.Length; i++)
        {
            characters[i].position = m_simulation.GetPosition(m_agents[i]);
            Vector3 toTarget = target.position - characters[i].position;
            m_simulation.SetPrefVelocity(m_agents[i], Vector3.ClampMagnitude(toTarget, speed));
        }

        m_simulation.Schedule(Time.deltaTime); // in the background, until the next frame
    }

    void OnDisable() { m_simulation.Dispose(); }
}
```

## What usually goes wrong

**Agents**
- `AgentSettings.Default` isn't meant to be used as it is: with `timeHorizon` at 15 and `maxSpeed` at 20, agents hesitate, then dash. Use the values above. `new AgentSettings()` is worse, everything in it is zero.
- Steer with `SetPrefVelocity`. The velocity is a result, replaced by each step.
- The preferred velocity is kept until it changes. Agents don't stop at their goal by themselves, and shake around it unless they slow down when getting close, hence `ClampMagnitude`.
- Their elevation (Y on the XZ plane) never changes. To follow the ground, set it with `SetPosition`.
- Agents ignore whatever doesn't overlap them vertically. They go up from their position by their `height`, only 0.5 by default.
- Perfectly symmetric situations get stuck. Give agents slightly different speeds and radii. If two of them are exactly face to face, add a bit of noise to their preferred velocity.

**Obstacles**
- They are points in world space, and their order matters. Counter-clockwise when seen from above, a polygon is solid: agents stay out. Clockwise, it is the limits of an area: agents stay in. Two points make a wall.
- On the XZ plane, counter-clockwise is `(-x, -z)`, `(+x, -z)`, `(+x, +z)`, `(-x, +z)`. Reverse them for the limits of an area.
- The elevation of points is ignored. By default, an obstacle goes from 0 to 1: anywhere else, set the `baseline` and `height` of its `ObstacleSettings`, or agents go right through.
- Agents can't go through an opening narrower than twice their `radiusObst`, and need 3 times their `radiusObst` not to slow down.
- Agents don't step aside for an obstacle that moves: it goes over them. That's fine for a door (`isDynamic: true`, then `SetObstaclePoints`). For a vehicle or the player, add an agent with `navigationEnabled = false` instead. Before each step, give it its position as well as its velocity, which is what others rely on to see it coming: if you only have its position, that's how far it moved divided by `Time.deltaTime`.

**Raycasts**
- For an answer right away, call `ScheduleRaycasts` then `Complete`. If a step is running, rays wait for it and see its result.
- A wall doesn't hide who is behind: the closest agent and the closest obstacle are both reported. Compare their distances.
- Rays travel flat, at the elevation of their origin. Cast from eye level, they go above everything that still has its default height.
- Cast all the rays of a frame with a single `ScheduleRaycasts`.

**Jobs**
- An agent is at `AgentId.index` in `positions`, `velocities`, `prefVelocities` and `settings`. Removed agents leave unused items behind them.
- Get these arrays from the simulation each time. Adding agents may replace them.
- Give `Schedule` the handle of the jobs that write to them, and have the ones that read results depend on what it returns. Complete your own jobs before the simulation.
- On the main thread, call `Complete` before accessing an array. Only the `Get` and `Set` methods do it by themselves.

**Compilation**
- `Random` is in both `UnityEngine` and `Unity.Mathematics`. In files that use both, write `UnityEngine.Random`.
- There is nothing to set up, except for scripts that have their own assembly definition. It needs references to `Nebukam.ORCA` and `Unity.Mathematics`, as well as `Unity.Collections` and `Unity.Burst` for jobs.

## Checking that it works

A simulation doesn't need a scene nor play mode. In an edit mode test, or a static method run with `-batchmode -executeMethod`, call `Run(1f / 60f)` in a loop, then look at where agents are: did they reach their goal, do some of them overlap, is anyone inside a wall?

## Going further

The documentation explains each setting, and why things behave the way they do. It is available as Markdown, at `https://raw.githubusercontent.com/wiki/Nebukam/com.nebukam.orca/` followed by:

- `Getting-Started.md`: the three ways of running steps
- `Ingredients/Agent.md`: how to choose each setting, what to do when something looks off
- `Ingredients/Obstacle.md`, `Ingredients/Raycast.md`
- `Examples/Using-Jobs.md`: steering and moving thousands of agents, some of them being added and removed
