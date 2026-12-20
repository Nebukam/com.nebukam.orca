# Changelog

## [2.0.1]

### Fixed

- Jobs given to `Schedule` while the previous step wasn't completed were not waited for by `Complete`, `TryComplete` and `Dispose`.
- Ignoring `ORCALayer.ANY` wasn't enough to ignore agents and obstacles whose layers were set by negating some, as in `~ORCALayer.L1`.
- Using a simulation after `Dispose` could read freed memory in builds. It throws an `ObjectDisposedException` now, `Exists` returns false, and `agentCount` and `obstacleCount` are zero.

### Changed

- Internal cleanup: what was written in several places now has a single one. Agents behave the same, and steps take the same time.

### Removed

- The Doxygen configuration of v1, which was still in `Documentation~`.

## [2.0.0]

A rewrite, as a standalone package. See the [README](README.md#upgrading-from-v1) for how to upgrade.

### Added

- `ORCASimulation`, a single object replacing `ORCABundle`, `ORCA` and all the groups and processors.
- Agents' data can be read and written from jobs, and these jobs can be chained with the simulation.
- Agents can be teleported, added and removed at any time, as well as obstacles.
- New samples: Getting Started, Ring, Moving Obstacles, Raycasts, and Crowd with its 10,000 agents. They replace the previous ones, which were only visible in the scene view.
- A skill for AI agents to know how to use the package, see the [README](README.md#ai-agents).
- Tests.

### Changed

- Requires Unity 6, and nothing else: N:Common, N:JobAssist and the Git Dependency Resolver aren't needed anymore.
- Agents are `AgentId` handles instead of objects. Likewise, obstacles are `ObstacleId` handles.
- Up to 9 times faster, with next to nothing done on the main thread.
- Raycasts are requested when needed instead of being registered, and see agents where they are at the end of the step.
- Static obstacles can be modified too. The only difference with dynamic ones is how they are grouped to be processed.
- Long obstacle segments don't have to be subdivided anymore.
- Obstacles are looked for within `radiusObst` instead of `radius`.
- Agents with `maxNeighbors = 0` move without avoiding other agents. They used to be stuck.

### Fixed

- Dynamic obstacles stayed where they were first added (#12).
- Agents could enter obstacles, as the distance to them was wrong when getting in contact.
- Moving an agent while a step was running had no effect (#4).
- Steps were using the duration of the previous one, and the first one didn't do anything.
- Raycasts returned the wrong agent in simulations with more than 10 of them, and never hit anything on the XZ plane.
- `Raycast.twoSided` had no effect and couldn't be set.
- Open paths (`Obstacle.edge`) were closed.
- Agents at the exact same position never moved apart.
- Agents were lost for good if their preferred velocity was invalid, even once, which is what normalizing a zero vector gives.
- New agents and obstacles could inherit the settings, velocity and points of previously released ones.

### Removed

- `neighborElevation`, which had no effect.
- Sharing groups of obstacles between several simulations.

## [1.1.9] - 2024-07-30

Last version of the [first implementation](https://github.com/Nebukam/com.nebukam.orca/tree/archive/v1).
