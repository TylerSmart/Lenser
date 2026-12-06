# Using This Repository as a Project Template

This guide explains how to turn **FullStackTemplate** into a brand-new full-stack `.NET 10 + Angular 22` project while preserving clean upstream merge compatibility (`scripts/merge-template.ps1`).

---

## 1. Create a New Repository from the Template

1. Create a new repository using **FullStackTemplate** (or clone and add `template` as a second remote so you retain commit ancestry for future updates):
   ```powershell
   git clone https://github.com/TylerSmart/FullStackTemplate.git my-new-project
   cd my-new-project
   git remote rename origin template
   git remote add origin https://github.com/<your-username>/<my-new-project>.git
   git push -u origin main
   ```

---

## 2. Keep Generic `App.*` Structure, Customize Branding Only

To keep future [`scripts/merge-template.ps1`](../scripts/merge-template.ps1) template merges conflict-free, **do NOT rename** `API/`, `Client/`, `Core/`, `Data/`, `Infrastructure/`, `Tests/`, `App.slnx`, or the `App.*` C# namespaces.

Instead, customize only the isolated branding, runtime config, and domain files:

1. **Frontend Branding (`Client/src/app/app.branding.ts`, `Client/src/index.html`, `Client/public/site.webmanifest`, `Client/public/icons/`):**
   - Update `APP_NAME`, `APP_STORAGE_PREFIX`, `APP_BRAND_ICON`, `APP_BRAND_MARK_SRC`, and `APP_LOGIN_SUBTITLE` in `Client/src/app/app.branding.ts`.
   - Update `<title>`, `application-name`, and `apple-mobile-web-app-title` in `Client/src/index.html` and manifest metadata in `Client/public/site.webmanifest`.
2. **Backend, Database & Local Port Identity (`API/appsettings*.json`, `API/App.API.csproj`, `docker-compose.yml`):**
   - Set `App:Name`, `ConnectionStrings:DefaultConnection` database name, `Authentication:Jwt:Issuer`, `Authentication:Jwt:Audience`, and dev/prod JWT secrets.
   - Generate a fresh `<UserSecretsId>` GUID in `API/App.API.csproj`.
   - Set unique Docker Compose `name:`, `container_name:`, and volume names in `docker-compose.yml`.
   - Run `.\scripts\randomize-ports.ps1 -IncludeDeployDocs` to automatically assign collision-free, non-excluded random ports for local SQL Server (`14340–14999`), API HTTP (`5100–5899`), API HTTPS (`7130–7899`), Angular dev server (`4210–4899`), and the production Docker host port (`49152–65535`) across `docker-compose.yml`, `API/`, `Client/`, `.vscode/launch.json`, `App.slnLaunch`, `.agents/AGENTS.md`, `README.md`, and `docs/deployment/` (avoiding ports used by Windows or sibling repositories).
3. **Domain Rules & PRD (`docs/prd.md`, `.agents/rules/domain.md`):**
   - Add your `docs/prd.md` and document your domain entities and invariants in `.agents/rules/domain.md` instead of editing shared `.agents/rules/*.md` files.
4. **Regenerate Initial Migration (Optional for Fresh Forks):**
   - Once you replace or extend the starter `TodoItem` slice, update `AppDbContext`, run:
     ```powershell
     .\scripts\ensure-local-infra.ps1
     dotnet ef migrations add <YourInitialDomainMigration> --project Data/App.Data.csproj
     dotnet ef database update --project Data/App.Data.csproj
     dotnet csharpier format Data/Migrations
     ```

---

## 3. Replacing the Sample `Todo` Vertical Slice

The template includes a minimal end-to-end **`TodoItem`** CRUD feature so you have a working reference pattern across every layer:

| Layer                               | Files in the Sample `Todo` Slice                                                                                                                                                                                      |
| ----------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| **Core (Contracts & DTOs)**         | `Core/Todos/TodoModels.cs`, `Core/Todos/ITodoService.cs`                                                                                                                                                              |
| **Data (EF Core Entity & Service)** | `Data/Entities/TodoItem.cs`, `Data/Configurations/TodoItemConfiguration.cs`, `Data/Services/TodoService.cs` (`DbSet<TodoItem>` in `Data/AppDbContext.cs` & registration in `Data/DataServiceCollectionExtensions.cs`) |
| **API (Controller & MCP)**          | `API/Controllers/TodosController.cs`, `API/Mcp/TodoMcpTools.cs`                                                                                                                                                       |
| **Integration Tests**               | `Tests/API.IntegrationTests/TodoIntegrationTests.cs`                                                                                                                                                                  |
| **Angular Client**                  | `Client/src/app/core/models/todo.models.ts`, `Client/src/app/core/services/todo/`, `Client/src/app/features/dashboard/`                                                                                               |

See [Upstream Template Sync Guide](template-sync.md) for pulling future template updates into your fork.
