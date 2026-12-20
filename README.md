![version](https://img.shields.io/badge/dynamic/json?color=blue&label=version&query=version&url=https%3A%2F%2Fraw.githubusercontent.com%2FNebukam%2Fcom.nebukam.orca%2Fmain%2Fpackage.json)
![license](https://img.shields.io/badge/license-MIT-black.svg)
![unity](https://img.shields.io/badge/Unity-6-black.svg)
[![doc](https://img.shields.io/badge/documentation-darkgreen.svg)](https://github.com/Nebukam/com.nebukam.orca/wiki)

# N:ORCA
#### Optimal Reciprocal Collision Avoidance for Unity

N:ORCA adds _local collision avoidance_ to your Unity projects. You create a simulation, tell each agent where it would like to go, and they smoothly avoid each other as well as obstacles, without any collider nor physics.

<a href="https://youtu.be/bi5MaKt6pV4"><img width="1920" height="720" alt="image" src="https://github.com/user-attachments/assets/400e494b-4574-49c6-8476-ab3fc4c95d5e" /></a>  


It is not a pathfinding solution on its own: it takes care of what is right in front of agents, and works best along with something that tells them where to go, such as A* or vector fields.

- **Fast**: multithreaded, with the job system & Burst. [10,000 agents take about a third of a millisecond](#performance), and nothing from the main thread.
- **2D & 3D friendly**: agents move on either the XY or the XZ plane.
- **Elevation**: agents and obstacles that aren't at the same height ignore each other.
- **Obstacles** of any shape, that can be moved and reshaped at any time.
- **Layers**, to choose who avoids what.
- **Raycasts** against agents and obstacles.

This page is the short version. The [**documentation**](https://github.com/Nebukam/com.nebukam.orca/wiki) has everything else: what each setting does and how to choose its value, diagrams, complete examples, and what to check when something looks off.

## Installation

Requires Unity 6. Open _Window > Package Management > Package Manager_ (_Window > Package Manager_ in Unity 6.0), choose _+ > Install package from git URL_ and paste:

```
https://github.com/Nebukam/com.nebukam.orca.git
```

That's it, there is nothing else to install. [Samples](#samples) can be imported from the same window. If something goes wrong, see [Troubleshooting](https://github.com/Nebukam/com.nebukam.orca/wiki/Installation#troubleshooting).

> Coming from version 1? See [Upgrading from v1](#upgrading-from-v1). It is still there, on the [archive/v1](https://github.com/Nebukam/com.nebukam.orca/tree/archive/v1) branch: add `#1.1.9` to the URL to keep using it.

## Quick start

```CSharp
using Nebukam.ORCA;
using UnityEngine;

public class MyCrowd : MonoBehaviour
{
    public Transform[] characters;
    public Transform target;

    ORCASimulation m_simulation;
    AgentId[] m_agents;

    void OnEnable()
    {
        // 3D, characters walk on the XZ plane.
        m_simulation = new ORCASimulation(AxisPair.XZ);

        AgentSettings settings = AgentSettings.Default;
        settings.radius = 0.4f;
        settings.maxSpeed = 4f;
        settings.timeHorizon = 2f; // how long in advance they react to each other, in seconds

        m_agents = new AgentId[characters.Length];
        for (int i = 0; i < characters.Length; i++)
            m_agents[i] = m_simulation.AddAgent(characters[i].position, settings);
    }

    void Update()
    {
        // Wait for the step started during the previous frame, if it isn't over already.
        m_simulation.Complete();

        for (int i = 0; i < characters.Length; i++)
        {
            characters[i].position = m_simulation.GetPosition(m_agents[i]);

            // Where it would go if it was alone.
            Vector3 toTarget = target.position - characters[i].position;
            m_simulation.SetPrefVelocity(m_agents[i], Vector3.ClampMagnitude(toTarget, 3f));
        }

        // Start the next one, in the background.
        m_simulation.Schedule(Time.deltaTime);
    }

    void OnDisable() => m_simulation.Dispose();
}
```

Agents can be added, removed and modified at any time. If a step is running, the simulation waits for it first: for the best performance, do it between `Complete` and `Schedule`.

[Getting Started](https://github.com/Nebukam/com.nebukam.orca/wiki/Getting-Started) goes through all that step by step, along with the other ways of running a simulation. The default settings are seldom the ones you need, here is [what they do and what to start with](https://github.com/Nebukam/com.nebukam.orca/wiki/Agent#settings).

### From jobs

The methods above go through the main thread, one agent at a time. With thousands of them, work on the arrays of the simulation from your own jobs instead. An agent is at `AgentId.index`, and stays there until it is removed.

```CSharp
JobHandle steering = new MySteeringJob
{
    positions = simulation.positions,
    prefVelocities = simulation.prefVelocities
}.Schedule(simulation.positions.Length, 256);

JobHandle step = simulation.Schedule(Time.deltaTime, steering);

JobHandle rendering = new MyRenderingJob { positions = simulation.positions }.Schedule(transforms, step);
```

See the _Crowd_ sample for a complete example, and [Using Jobs](https://github.com/Nebukam/com.nebukam.orca/wiki/Using-Jobs) for what to look out for, such as agents being added and removed.

## Obstacles

```CSharp
// A solid polygon: points go counter-clockwise, seen from above.
ObstacleId crate = simulation.AddObstacle(points);

// Something that moves often.
ObstacleId door = simulation.AddObstacle(points, isDynamic: true);
simulation.SetObstaclePoints(door, newPoints);
```

- **Two points** make a wall that works from both sides.
- **Clockwise** polygons are inside out: agents can't leave them. Use it for the limits of an area.
- With `ObstacleSettings.edge`, points are an **open path** instead of a closed polygon. It only blocks agents coming from its right.
- The **elevation** of points is ignored: by default, obstacles go from 0 to 1. If your ground is anywhere else, set the `baseline` and `height` of their `ObstacleSettings`, or agents go right through.
- Avoid acute angles in concave polygons, as well as polygons crossing themselves. It's fine if different obstacles overlap.
- Agents see where obstacles are, not where they are going: they don't get out of the way of one that moves, however slow it is. For something they should make way for, like a vehicle, use an agent with `navigationEnabled = false` and update its position & velocity yourself. The _Moving Obstacles_ sample has both.

See [Obstacles](https://github.com/Nebukam/com.nebukam.orca/wiki/Obstacle) for diagrams of all that, and for the settings they have.

## Raycasts

```CSharp
var rays = new NativeArray<ORCARaycast>(1, Allocator.Persistent);
var hits = new NativeArray<ORCARaycastHit>(1, Allocator.Persistent);

rays[0] = new ORCARaycast(origin, direction, distance);
simulation.ScheduleRaycasts(rays, hits);
simulation.Complete();

if (hits[0].hitAgent) { Debug.Log($"{hits[0].agent} at {hits[0].agentPoint}"); }
```

See [Raycasts](https://github.com/Nebukam/com.nebukam.orca/wiki/Raycast) for what rays report exactly, and why they may not hit anything.

## Samples

Import them from the _Samples_ tab of the package, in the Package Manager, then open their scene and press Play. They work with the built-in render pipeline as well as with URP.

| | |
| :--- | :--- |
| **Getting Started** | Characters following a target around walls. There is one agent for each of them, and everything is done from `Update`: start with this one. |
| **Ring** | 2D agents on a circle, all going to the opposite side at the same time. |
| **Moving Obstacles** | Two crowds going through a sliding gate, which is an obstacle, and getting out of the way of rolling boulders, which are agents. |
| **Raycasts** | What an agent sees around it, among walls and other agents, with hundreds of rays per frame. |
| **Crowd** | 10,000 agents steered, simulated and rendered from jobs. |

## AI agents

The package comes with a [skill](AIAssistantSkills/nebukam-orca/SKILL.md): a page that tells AI agents how to use it, which sample to start from, and what usually goes wrong. They may not see the package otherwise, as it is installed in a folder that searches skip.

- **Unity's Assistant** finds it by itself. Allow it in _Preferences > AI > Skills_.
- **Claude Code, Codex, Cursor and others** need a copy of it in your project. Run this from its folder:
  ```
  npx skills add Nebukam/com.nebukam.orca
  ```
- For anything else, or if you'd rather not have a copy, add this line to the `AGENTS.md` or `CLAUDE.md` of your project:
  ```
  Before writing code that uses N:ORCA, read Library/PackageCache/com.nebukam.orca@*/AIAssistantSkills/nebukam-orca/SKILL.md
  ```

## Performance

Duration of a step, in a packed crowd where each agent avoids 15 others, in a build running on a Ryzen 9 9950X3D:

| | v1 | v2 | v2, 8 threads |
| :--- | ---: | ---: | ---: |
| 1,000 agents | 0.24 ms | 0.08 ms | 0.09 ms |
| 10,000 agents | 1.97 ms | 0.33 ms | 0.69 ms |
| 50,000 agents | 11.5 ms | 1.44 ms | 3.5 ms |
| _main thread_, 50,000 agents | 5.9 ms | 0.02 ms | 0.02 ms |

What matters the most is `maxNeighbors`, then how far agents look: `neighborDist`, and `timeHorizonObst * maxSpeed` for obstacles.

## Upgrading from v1

Version 2 is a rewrite. Other N:Packages aren't needed anymore, agents became handles on data owned by the simulation, and there is a single object to deal with:

| v1 | v2 |
| :--- | :--- |
| `new ORCABundle<Agent>()`, or `new ORCA()` with its groups | `new ORCASimulation(plane)` |
| `agents.Add(position)`, `bundle.NewAgent(position)` | `AddAgent(position, settings)`, returns an `AgentId` |
| `agent.Release()` | `RemoveAgent(id)` |
| `agent.pos`, `agent.velocity`, `agent.prefVelocity` | `GetPosition(id)`, `SetPosition(id, value)`..., or the `positions` array... |
| `agent.radius`, `agent.maxSpeed`... | The same fields in `AgentSettings` |
| `staticObstacles.Add(points)` | `AddObstacle(points)` |
| `dynamicObstacles.Add(points)` | `AddObstacle(points, isDynamic: true)` |
| `obstacle.Offset(offset)` | `SetObstaclePoints(id, points)` |
| `obstacle.thickness`, `obstacle.edge`... | The same fields in `ObstacleSettings` |
| `raycasts.Add(origin, direction, distance)` | `ScheduleRaycasts(rays, hits)` |
| `bundle.orca.Schedule(dt)`, `TryComplete()`, `Complete()`, `Run(dt)` | The same methods on the simulation |
| `bundle.Dispose()`, `orca.DisposeAll()` | `Dispose()` |

`AxisPair` is now part of `Nebukam.ORCA` instead of `Nebukam.Common`. `AddObstacle` takes an array or a span: call `ToArray()` on a list, and reverse the points yourself where you were using `inverseOrder`.

Agents avoid each other the way they did, apart from a few cases that used to go wrong, such as two of them at the exact same position. Things are different around obstacles, as v1 had several issues there: see the [changelog](CHANGELOG.md).

## Credits

The core calculations & equations are the ones of the [RVO2 Library](http://gamma.cs.unc.edu/RVO2/).
