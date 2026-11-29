# Match result team identity

The optional native postgame `gameTeamId` comes from `PortalWarsUIMatchStatusTeamViewModel.TeamID.TeamID`. This differs from the presentation ordinal `index`; it must never be inferred from team ordering or a name such as Alpha. The Lua reader bounds IDs to 0..31, and the desktop rejects malformed or duplicated IDs. The upload omits team metadata for FFA.

The backend maps logged Team_n winners through this ID and the captured team display name. Previous captures without IDs still contribute their existing stats and scores, but cannot establish a named team winner. No polling, game writes, historical replay or in-progress recovery was added.

A local preview is built in artifacts/results-preview/app. This source change does not publish a new stable SGL desktop release. The Lua and .NET validation suite cover optional old captures, distinct presentation/game IDs, malformed values, duplicate IDs and FFA omission.
