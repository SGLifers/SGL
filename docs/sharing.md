# Sharing maps and gamemodes

Maps and Gamemodes each include **Installed**, **Community** and **My uploads**. Installed contains local copies, Community contains public content, and My uploads contains your publications, including legacy unlisted items. The map Community view combines the Architects catalog and SGL uploads, with a source filter. Portable `.sglpack` files work without a service or account. Online sharing requires the administrator to deploy the service and configure its Discord application first. The deployed service endpoint is embedded in the app.

## Publish several items

1. In **Maps** or **Gamemodes → Installed**, select items with Ctrl+click or Shift+click. Choose **Publish selected…**. You can also start from **My uploads → Publish local…**.
2. Choose **Separate uploads** to publish up to 20 installed maps and saved gamemodes together. Click entries to include or remove them. Save editor changes first.
3. Review the description, credits, change note and visibility. The default is **Private**. Leave credits blank to use the credits from each source.
4. Confirm the list. Each item keeps its own name. Look for maps in **Maps → My uploads** and modes in **Gamemodes → My uploads**.

SGL reuses unchanged uploads tracked on this PC for this account and visibility. Changed files or map tags create new revisions of those uploads. Changing visibility creates a separate publication. When a batch stops, completed items remain available. Retry the selection to reuse them. The service allows 20 new map file uploads and 100 publications per account per day.

## Share a playlist

1. In **Hosting**, pick a playlist and choose **Share / browse**. Check the title, mode selections and map lists in the right panel.
2. Sign in with Discord to publish. Leave **Public in Community** checked for a public playlist or clear it for a private upload. Choose **Publish…** and confirm. To publish a new revision, select an item in **My uploads** and choose **Replace selected upload…**. Review the visibility before confirming.
3. Other hosts open **Share / browse → Community**, select the playlist and choose **Review selected**. Review any missing items and choose **Save a local copy**. Existing names receive a number. Local edits are independent of later uploads.

For offline sharing, use **Export file…** and send the resulting `.sglplaylist` file. The recipient chooses **Import file…** and reviews the playlist before saving.

The definition includes map lists, mode links, faction groups and pinned map identities. Custom maps and modes are separate downloads. Share those using map packs or gamemode uploads, then install them before hosting. A custom map must match its saved file ID. A custom gamemode must have a unique matching name. Use **Edit playlist** to replace missing items. The playlist file excludes hosting settings, bans and play history.

## Share a map pack

In **Maps → Installed**, select two or more maps and choose **Publish selected… → Map pack**. Choose 2–20 maps totaling up to 128 MB. Enter a pack title and review visibility. The first selected map supplies the cover. Publishing also shares the individual maps at the selected visibility. Choose **Public** for a community pack.

Each pack pins the selected map revisions. Editing an individual upload leaves the original pack unchanged. To share a new pack revision, use **My uploads → Publish update** and review the complete map list. Only locally matched maps can be preselected. If a required map becomes private, people without access can no longer install that pack.

To install, close Splitgate, open **Maps → Community**, select **Map packs** in the source filter and choose a pack. Review its list and choose **Install selected revision**. SGL checks every map before committing the save index, creates one backup for the changes and preserves local edits. Reinstalling skips tracked maps that already match. Installing a pack does not remove other maps.

For offline sharing, use **Export local package**. Both players need a version of SGL that supports map packs. Earlier releases still support single items and paired bundles.

## Send a portable package

1. Open **Maps or Gamemodes → My uploads → Publish local…**.
2. Choose **Map**, **Gamemode**, **Map pack** or **Map + gamemode bundle** and select your local content. The current gamemode editor can be exported before saving it to the game.
3. Select **Export local package** and send the `.sglpack` file to another player.
4. The recipient chooses **Maps or Gamemodes → Community → Import package**, reviews the contents and installs with Splitgate closed.

SGL validates the package, makes a complete game-save backup and registers both bundle entries in one transaction. A bundle also creates a local map-to-mode association. Players select the map and mode separately in the custom lobby. Recipients must already have saved a custom gamemode once so SGL can determine their save ownership.

Offline files preserve creator credits, but their claimed account identities are not authenticated. Imported files never acquire the service's verified attribution status. Packages contain map/configuration data, not executable installers.

## Map images

SGL **0.3.4 or later** shows image thumbnails for shared maps and map/gamemode bundles, plus a larger preview for the selected revision. Bundle previews use their pinned map revision. Existing publications with an embedded `Screenshot.jpg` gain previews without republishing when their screenshot was accepted by the service (JPEG, up to 2 MB).

Previews load separately from the map download and are cached in memory. Missing, expired or invalid images show a placeholder and do not prevent installation. Private-map previews require access; making a bundle's map private removes its anonymous preview. Changing revisions updates the displayed image.

The Discord sign-in button is hidden while a valid SGL session is active. Sign out or let the session expire to show it again.

## Map tags and discovery

Shareable tags and the tag/publisher filters require **SGL 0.3.3 or later**. Version 0.3.2 keeps tags local.

Select a map in **Maps → Installed → Edit local tags…** and enter comma-separated labels such as **TDM, 1v1, Friday event**. A map supports up to 20 tags of 40 characters each. The publication form previews the tags that will be included.

Tags travel with online map publications, map/gamemode bundles and portable packages. Each published revision retains its own tags; tag-only edits create a new revision and reuse the existing map file when its contents are unchanged. Existing published items have no tags until their owner publishes a tagged revision. Older clients that omit tags preserve the current labels during updates.

Installing a map imports its pinned revision's tags. Later installations update tags that the host has left unchanged. If the host has added or removed tags locally, SGL preserves that complete personal tag set. A separate map copy receives the incoming tags. Tag edits are shared only when the host explicitly publishes or exports the map again.

In **Maps or Gamemodes → Community**, enter an exact **Tag** and/or a **Creator** (publisher name or Discord ID), then choose **Apply filters** or press Enter. Matching ignores case; creator filtering uses partial publisher names or IDs, not free-form original-author credits. Filters apply to public items, or your own items in **My uploads**, and continue through **Load more**. Empty result pages do not mean the remaining pages have no matches. **Search** narrows the downloaded results by title, description, publisher or tags. **Clear filters** starts a fresh listing.

## Publish online

Once the service is configured, sign in using **Sign in with Discord**. SGL requests only the Discord `identify` scope. It does not join servers, read messages, or post to Discord.

Choose the content, enter a title, credits and change note, then select visibility:

| Visibility | Access |
| --- | --- |
| Public | Listed in the library; anyone can read/download it. |
| Private | Only the publishing account can read/download it. |

New uploads use Public or Private visibility. Existing unlisted uploads remain in My uploads. Publishing no longer copies a share link; use portable packages to send content directly.

Publishing is an explicit action. Local saves, local Git history, Windows usernames, CloudSave ownership and local paths are not automatically uploaded. Map archives retain their own embedded metadata; review those files before publishing. Public profiles expose Discord ID, display name and avatar. Credits identify original map authors separately from the account uploading a file.


Cancel stops further requests; revisions that already completed remain published. Bundle assets are published before the final bundle, so an interrupted publication can leave individual map or mode items in My uploads.

## Edits, revisions and installation

The publisher can add immutable revisions to an item. Other members use **My own version of selected shared item** to publish a fork with an upstream item/revision reference and original credits. A Discord identity is attached by the service, not accepted from the uploaded file. Display names can change; the Discord ID remains the identity reference. This attribution identifies the uploader/editor and does not prove ownership of the underlying map.

Use **Compare revisions** for named gamemode-setting differences. Map revisions retain separate binary versions and hashes; geometry comparisons are not provided. Use **Load older revisions** to browse beyond the first page. Installing an older revision is an explicit restore operation; it preserves later service revisions and makes a local backup.

A bundle pins one map revision and one mode revision. Publishing a newer map or mode does not silently change existing bundles. Public bundles require public dependencies; unlisted bundles cannot reference private dependencies. Making an item public exposes its retained revision history. The app creates separate dependency publications where needed to avoid exposing previously private history through a public bundle. Changing dependencies to private later can make a previously shared bundle unavailable.

Installation uses recipient save ownership and retains stable local identities for clean updates. When an installed shared item has local edits, SGL installs a separate copy and keeps those edits. Reinstalling an unchanged revision does nothing. Offline files with a different revision also install as copies. Hash/size checks detect corruption; online attribution is only as trustworthy as the configured service.

Local tracking lives under `%LOCALAPPDATA%\SGL\Profiles\<profile>\shared-library.json`. Full game backups live under `<CloudSave>\Backup\SGL-*`; shared-install receipts include recovery tracking. Per-user publication mappings are separate from installation mappings. Sessions are encrypted with Windows DPAPI for the current user; Discord access tokens and client secrets are not stored on the PC. Signing out clears the local session and attempts server-side revocation. Unreachable-server sessions expire after 30 days.

## Service budget pauses

The sharing service has account-wide monthly cost alerts at 50%, 80% and 100% of its configured budget (default $30). When AWS reports a breach of the full budget, the guard pauses the online API and S3 uploads/downloads. Local editing, local history, backups and portable package sharing continue to work. Only an authorized operator can restore the online service; it does not reopen automatically next month. See the [operator budget guide](../sharing/README.md#budget-alerts-and-automatic-cutoff).

Billing data can be delayed, and storage/monitoring costs continue while paused. These controls reduce further sharing activity; they do not guarantee an exact spending ceiling. Operators must confirm monitoring email delivery and complete the live cutoff checks before community rollout.

## Known limitations

Shared editing is owner-only with forks; collaborative permissions, cloud deletion/moderation controls, notifications and map geometry diffs are not included. Operators can hide abusive items through the private administrative datastore. Published revisions and content are retained; there is no automatic cloud garbage collection. A previously issued download URL can remain usable for up to 15 minutes after visibility changes. Deleting a local item does not remove its cloud publication.

## Local copies and cloud revisions

Cards distinguish Architects catalog maps from SGL uploads and show installed state. Tracked SGL copies can show **Local edits** and **Update available** independently. Your upload cards also show visibility. Bundles appear in both content sections because they contain a map and a gamemode. Where SGL knows the publication-to-local identity, **Open installed copy** returns to the local item. Local deletion never deletes an upload.

Select one publication to inspect or install an exact revision. Multi-selection installs the latest revisions, and catalog maps already installed are skipped. A cloud failure leaves local editing and the cached map catalog available.

Use **Publish mode** from the local editor or **Publish selected…** from Installed to prepare a publication. **Publish update** is restricted to your own uploads; **Save as my version** retains the original publication as the fork parent. Choose the local content to upload before publishing. Sign-out clears cached private upload views.
