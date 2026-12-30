# GlurSolutions.Web

An ASP.NET Core admin app for managing the portfolio projects shown on [glursolutions.com](https://glursolutions.com). It is for the site owner, who edits content in a browser instead of in the website's code. Content is stored in SQL Server and copied as JSON files to Azure Blob Storage, where the website reads it, so visitors never query the database.

## Features

- **Projects**: create, edit, reorder, publish, unpublish and delete portfolio projects.
- **Slideshows and notes**: add "Process" and "Improvement" slideshows, plus "Feedback" and "Improved" side-panel notes.
- **Skills**: manage the filter pills and project card tags.
- **Highlights and timeline**: review problem-and-fix highlights and dated milestones, then publish the ones you tick.
- **DevAssist drafts**: import highlight drafts and retaken screenshots from Azure Blob Storage.
- **Picture uploads**: upload highlight pictures, which the browser resizes and converts to WebP.
- **Sensitive text warnings**: publishing highlights pauses if the text seems to contain an email address, phone number, street address, IP address, password or key. Confirming a warning only covers the exact text it was about.
- **Website snapshots**: saving published content automatically uploads fresh JSON files to Azure Storage.
- **Protected admin**: a single account with password sign-in, lockout after failed attempts and an origin secret in production.

## Requirements

- .NET 10 SDK.
- SQL Server. The development settings use LocalDB (`(localdb)\MSSQLLocalDB`).
- An Azure Storage account for publishing and drafts:
  - A `snapshots` container for the website's JSON files. The app does not create it.
  - A private `highlight-drafts` container, if you use DevAssist drafts.
  - A public picture container and a SAS that can only create files, if you upload or publish highlight pictures.
- A blob container holding `CHANGELOG-vX-Y-Z.md` files for each project that imports drafts or shows version history. Its anonymous access level must be "Container".
- DevAssist, only for generated highlight drafts.
- Outside Development, a proxy such as a Cloudflare Worker that sends the `X-Origin-Secret` header.

## Installation

These steps set up a local copy.

1. Clone the repository.

   ```bash
   git clone https://github.com/GLUR-DEV/GlurSolutions-DB-ASP.NET-Web-App.git
   cd GlurSolutions-DB-ASP.NET-Web-App
   ```

2. Create a password hash. The command asks for a password of at least 14 characters, twice. It prints the hash and saves nothing.

   ```bash
   dotnet run -- hash-password
   ```

3. Store the admin account in user secrets.

   ```bash
   dotnet user-secrets set "Admin:Username" "<username>"
   dotnet user-secrets set "Admin:PasswordHash" "<the hash>"
   ```

4. To read drafts, add a storage connection string.

   ```bash
   dotnet user-secrets set "Storage:ConnectionString" "<connection string>"
   ```

   In Development, saving never updates the website, even with the live connection string. To try website updates locally, use a container of your own, for example `snapshots-dev`, and create it in Azure first:

   ```bash
   dotnet user-secrets set "Snapshot:Container" "snapshots-dev"
   dotnet user-secrets set "Snapshot:Enabled" "true"
   ```

   **Warning:** this only covers website updates. Importing, publishing or discarding highlight drafts still uses the drafts and pictures in the storage account you connect.

5. Start the app.

   ```bash
   dotnet run
   ```

   In Development, it creates or updates the database on start-up. It refuses to start if the database is not on this computer, so that it cannot change the live one by accident.

6. Open `https://localhost:7080/Admin` and sign in.

## Usage

### Sign in

Sign in at `/Admin`. The admin returns 404 if no username and password hash are set. In Development, it only answers requests from the same computer.

- Five failed attempts from one address lock it out for 15 minutes. IPv6 addresses on the same network (/64) count as one.
- A session ends after 30 minutes of inactivity, or 8 hours after sign-in.
- Changing the password hash signs out existing sessions.

### Manage skills

On **Skills**, give each skill a label (what visitors see) and a key (lower-case letters, numbers and single hyphens). Drag rows to set their order, then press **Save skills**. A skill used by a project cannot be deleted.

### Create and edit projects

1. On **Projects**, press **+ New project**.
2. Enter a title, a slug and a short description. The slug forms the page address, `projects.html?project=<slug>`, so changing it breaks old links.
3. Optionally fill in:
   - Summary, role, tools, timeframe and skills. Cards show the first three skills.
   - Card picture: a full `https://` address or a path on the website. Empty shows a placeholder. Addresses with an Azure access key (`sig=`) are refused, here and for every other picture.
   - Live site address and changelog container address. Each one adds a button on the project page.
   - GitHub repository (`owner/name` or the full GitHub address), which links DevAssist drafts to the project.
4. Press **Create project**. It goes to the bottom of the list and stays hidden unless you tick **Published**.

On the **Projects** list:

- Drag projects, or use the arrow keys on a handle, then press **Save order**.
- **Publish** and **Unpublish** show or hide a project on the website.
- **Delete** removes the project and everything in it. This cannot be undone.

### Add slideshows and slides

1. On the **Slideshows & slides** tab, add a slideshow with a kind (`Process` or `Improvement`) and a heading.
2. Press **Save slideshows**, then **Edit slides**.
3. Give each slide a stage label, title and caption, and optionally a picture and its description.
4. Press **Save slides**.

The website shows the first slideshow of each kind that has slides. To remove a row, tick **Delete** and save.

Once a project has published highlights, they replace its `Improvement` slideshow on the website. The `Process` slideshow stays below them until you untick **Show legacy slideshow** and press **Save slideshows**. Nothing is deleted, and slideshows the website leaves out are labelled **Hidden on website**. If you remove the highlights, both slideshows return, and the setting is remembered for the next time you publish some.

### Add side-panel notes

On the **Side-panel notes** tab, switch between **Feedback** and **Improved**. Each note has a heading and a line of text. Press **Save notes** to save both panels.

### Publish highlights and a timeline

On the **Highlights** tab, add entries by hand or import a draft.

1. Each highlight needs an area, version (such as `1.8.0`), title, problem and fix. Result, skill tags (up to 6) and release link are optional.
2. Optionally add an **After** picture, and a **Before** picture to compare it with. A Before picture needs an After one, and each picture needs a description.
3. Tick up to 5 highlights and drag them into order. The first ticked one is the lead.
4. Add milestones, each with a date, version and sentence. Tick up to 8 (the page suggests 5 to 8). They are shown oldest first.
5. Press **Save draft** to keep your work without changing the website, or **Publish** to make it live.

**Publish** replaces the approved highlights and timeline with the ticked ones and drops the rest. It also copies private draft pictures to the public container, applies any ticked project details and deletes the draft and its source files. If the text check finds something, confirm that it is fine to be public and publish again. The check does not look inside pictures.

**Upload from this device** accepts PNG, JPEG and WebP. The browser shrinks the picture to at most 1600 pixels on its longest side and converts it to WebP, which drops hidden details such as GPS data. The upload goes **straight to the public container**, before you publish. Pictures copied during a failed publish also stay public.

If a project's highlights were changed in another tab, saving or publishing from an older tab saves nothing and keeps your text on the page, so you can copy it to the current version.

**Discard draft** deletes the draft and its source files, and leaves approved highlights unchanged. **Remove highlights from the website** takes down all approved highlights and milestones.

Pictures are never deleted from the public container, because the app's key can only create files. When publishing, discarding, removing highlights or deleting a project leaves pictures that nothing uses, the page lists their addresses so you can delete them in Azure.

### Import DevAssist drafts

1. On the **Details** tab, set both the GitHub repository and the changelog container address.
2. Open **Highlights**. Waiting draft files for that repository are listed.
3. Press **Import**, or **Delete** to remove a file without importing it.

Importing does not change the website. Imported highlights start unticked. A "changes" draft keeps the approved highlights ticked above the new ones.

Retaken pictures are matched to highlights by their key. They replace the pictures on a card, or appear under **Not used** if DevAssist did not find them good enough. **Use these pictures** swaps them in.

### Highlight drafts

This is the file format the admin imports.

**Location.** Files go in the `highlight-drafts` container, in a lower-case `owner/name/` folder.

| File | Path inside that folder |
| --- | --- |
| Draft | `<draft-name>.json` |
| Retaken pictures | `pictures-<rest-of-name>.json` |
| Pictures for either file | `<file-name-without-.json>/<picture>.webp` |

Names used with pictures may contain only letters, numbers and hyphens (up to 80 characters). Picture names use lower-case letters, numbers and hyphens (up to 60 characters before `.webp`).

**Example.**

```json
{
  "schema": 1,
  "repository": "GLUR-DEV/Portfolio-Website",
  "mode": "fresh",
  "fromVersion": "1.0.0",
  "toVersion": "1.4.0",
  "highlights": [
    {
      "area": "Design",
      "version": "1.2.0",
      "title": "Menu is easy to read on phones",
      "problem": "Visitors on phones had to scroll sideways.",
      "fix": "The menu was rebuilt to fit any screen.",
      "result": null,
      "skills": ["HTML / CSS / JS"],
      "hasRelease": true,
      "commit": null,
      "why": "A change visitors notice.",
      "key": "menufix1",
      "pictures": {
        "before": { "version": "1.1.0", "card": "1-before.webp", "full": null, "alt": "The old menu." },
        "after": { "card": "1-after.webp", "full": "1-after-full.webp", "alt": "The new menu." },
        "sampleData": true,
        "note": null,
        "unused": null
      }
    }
  ],
  "milestones": [
    { "date": "2026-03-02", "version": "1.0.0", "text": "The website went live." }
  ],
  "suggestions": {
    "shortDescription": null,
    "summary": null,
    "tools": "C#, SQL",
    "timeframe": null,
    "skills": ["C#"]
  }
}
```

**Rules.**

- `mode` is `fresh`, `changes` or, for retaken pictures, `pictures`.
- A draft allows up to 12 highlights and 20 milestones. It needs at least one highlight, unless it is a `changes` draft with milestones.
- A pictures file needs 1 to 12 highlights, each with `key` and `pictures`.
- `unused` holds `before`, `after`, `sampleData` and `reason`.
- Versions must exist in the project's changelogs. A leading `v` is accepted.
- Milestone dates use `yyyy-MM-dd` and may be at most one day in the future.
- `commit` is 7 to 40 hexadecimal characters. The release link is built from `hasRelease` or `commit`.
- A draft file may be up to 256 KB and a picture up to 3 MB. No text value may exceed 4000 characters.
- Text over a field's publishing limit still imports, so you can shorten it on the page.
- Pictures missing from storage are dropped, with a note on the card.

### Website snapshots

Saving projects, order, publish state, slideshows, slides, notes or skills, and publishing or removing highlights, uploads these files to the `snapshots` container:

- `technologies.json`
- `projects.json`
- `project-<slug>.json` for each published project

Project files that are no longer needed are deleted. If no project is published, only files of projects in the database are deleted, in case the app is connected to the wrong database. Highlight drafts are never included.

If an update fails, the edit is still saved and every admin page shows a banner until the website is up to date. Press **Update website now**, or save again, to retry.

To refresh manually, set `Snapshot:Key` and send it in a request:

```bash
curl -X POST https://localhost:7080/internal/snapshot -H "X-Snapshot-Key: <key>"
```

`GET /healthz` returns `ok` without touching the database.

## Configuration

Locally, set secrets with `dotnet user-secrets`. In Azure, use app settings and write `:` as `__` (for example `Admin__Username`). Non-secret defaults are in `appsettings.json` and `appsettings.Development.json`.

| Setting | What it does | Default |
| --- | --- | --- |
| `ConnectionStrings:DefaultConnection` | Database connection. The app will not start without it. | Empty; LocalDB database `GlurSolutions` in Development |
| `Database:AllowRemote` | Lets a Development copy use a database on another computer. Start-up then updates that database's structure, and edits go straight into it. | `false` |
| `Admin:Username` | Admin account name. | None |
| `Admin:PasswordHash` | Output of `dotnet run -- hash-password`. | None |
| `Admin:OriginSecret` | Value the proxy must send in `X-Origin-Secret`. Required outside Development. | None |
| `Storage:ConnectionString` | Storage account for snapshots and drafts. | None |
| `Storage:PicturesContainerSas` | Public picture container address with a create-only SAS. | None (uploads off) |
| `Snapshot:Enabled` | Whether saving updates the website. | `false` in Development, otherwise `true` |
| `Snapshot:Container` | Blob container for the website's JSON files. | `snapshots` |
| `Snapshot:Key` | Key for `POST /internal/snapshot`. | None (requests refused) |
| `Seed:Enabled` | In Development, adds six placeholder projects to a database with no projects. | `false` |
| `Logging:LogLevel` | Log detail, set in `appsettings.json`. | `Information`; `Warning` for `Microsoft.AspNetCore` |
| `AllowedHosts` | Accepted host names, set in `appsettings.json`. | `*` |

The app turns off database connection pooling and waits at least 60 seconds to connect. This lets Azure SQL serverless pause when idle and wake again.

## Development

Run and build:

```bash
dotnet run
dotnet build --configuration Release
dotnet publish GlurSolutions.Web.csproj -c Release -o <folder>
```

Run the tests:

```bash
dotnet test Tests/GlurSolutions.Web.Tests
```

They need SQL Server LocalDB. They create a temporary database and use a stand-in for Azure Storage, so they never touch your own data or settings.

Database migrations are in `Data/Migrations` and use the `dotnet ef` tool. Outside Development they do not run on start-up, so apply them yourself **before** deploying, by running a script against the target database:

```bash
dotnet ef migrations script <last applied migration> --idempotent -o <file>.sql
```

Plain `dotnet ef database update` updates your local database.

### Deployment

Every push to `main`, or a manual run, triggers the GitHub Actions workflow. It builds, publishes and deploys to the Azure Web App `glurstudios-admin` (Production slot). It needs the repository secrets `AZURE_CLIENT_ID`, `AZURE_TENANT_ID` and `AZURE_SUBSCRIPTION_ID`.

### Screenshot setup

`.devassist/` lets DevAssist take screenshots of the admin with made-up content. It needs Node.js, SQL Server LocalDB and `sqlcmd`. To run it yourself, build first and use an existing empty data folder:

```bash
dotnet build GlurSolutions.Web.csproj -c Release
node .devassist/start-admin.mjs <port> <empty data folder>
```

It creates a database named `GlurScreenshots_<port>`, removes older screenshot databases and serves a signed-in admin on `http://127.0.0.1:<port>`.

## Project structure

- `Program.cs`: startup, services, `/healthz` and `/internal/snapshot`.
- `GlurSolutions.Web.csproj`: target framework and packages.
- `GlurSolutions.Web.slnx`: solution file.
- `appsettings.json`, `appsettings.Development.json`: settings.
- `Api/`: shapes of the snapshot JSON.
- `Data/`: database context, entities, migrations and placeholder seeding.
- `Pages/Admin/`: admin pages.
- `Pages/Index.cshtml`, `Pages/Error.cshtml`: home and error pages.
- `Security/`: sign-in, password hashing, lockout and request gate.
- `Services/`: snapshots, draft parsing, storage and content checks.
- `wwwroot/`: stylesheets and scripts.
- `Tests/`: automated tests.
- `Reference/`: static HTML of the website's landing and project pages.
- `Properties/launchSettings.json`: local launch profile.
- `.github/workflows/`: build and deployment workflow.
- `.devassist/`: screenshot setup.
