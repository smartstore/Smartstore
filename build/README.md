# Instructions how to build Smartstore



There are two options to build Smartstore and several ways to build Docker images and containers.

## Option 1 - Publish the entry host project

1. Open `Smartstore.slnx` in Visual Studio with .NET 11 support. The SDK is selected by `global.json`.
2. Use **Release** configuration
3. (Re)build the solution
4. Publish host project **Smartstore.Web**

## Option 2 - Run a build script

Run the build script corresponding with your target platform in the **build** directory: `build.{Platform}.cmd`. The resulting build is placed in the **build/artifacts/Community.{Version}.{Platform}/** directory. In addition, a zip archive is automatically created in **build/artifacts/**.

By default, the build script produces a platform-specific, self-contained application that includes: the ASP.NET runtime and libraries, the Smartstore application, and its dependencies. You can run it on any machine that doesn’t have the .NET runtime installed.

Smartstore uses Nuke ([https://nuke.build/](https://nuke.build/)) as its _build automation solution_, which makes it easy to customize the build process by editing the `src/Smartstore.Build/Smartstore.Build/Build.cs` file.

## Info about _src/Smartstore.Web/Modules_ directory

When the solution is built, all modules in `src/Smartstore.Modules/` are detected, compiled, and placed in the `src/Smartstore.Web/Modules/` directory. The application runtime uses this directory as a source from which to dynamically load modules. During development, however, the _Modules_ directory is irrelevant. You can safely delete it at any time.

## Creating Docker images

To create a Docker image run `build/dockerize.{Platform}[.nobuild].sh`.

### **dockerize.linux.sh**

1. Creates an Ubuntu 26.04 (`11.0-resolute`) base image including the complete ASP.NET runtime.
2. Builds the solution.
3. Publishes a framework-specific application within the Linux container.
4. Installs the native _wkhtmltopdf_ library which is required to generate PDF files.

### **dockerize.linux.nobuild.sh**

Much faster, but requires that the application was previously built and is located in `build/artifacts/Community.{Version}.linux-x64`.

1. Uses the Ubuntu 26.04 (`11.0-resolute`) ASP.NET runtime image.
2. Copies the build artifact.
3. Installs _wkhtmltopdf_ native library which is required to generate PDF files.

### **dockerize.windows.nobuild.sh**

Requires, that the application was previously built, is located in `build/artifacts/Community.{Version}.win-x64` and the Docker engine is running a Windows image.

1. Creates a Windows Nano Server LTSC 2025 (`11.0-nanoserver-ltsc2025`) base image. Use a compatible Windows container host.
2. Copies the build artifact.

## Creating Docker containers

To create a ready-to-run Docker container including a database server run `compose.{DbSystem}.sh`.

| command                  | Description                                                                                                                 |
| ------------------------ | --------------------------------------------------------------------------------------------------------------------------- |
| **compose.mysql.sh**     | Creates a composite Docker container including the **Smartstore** application image and the latest **MySql** image.         |
| **compose.sqlserver.sh** | Creates a composite Docker container including the **Smartstore** application image and the latest **MS SQL Server** image. |
| **compose.postgres.sh**  | Creates a composite Docker container including the **Smartstore** application image and the latest **PostgreSQL** image.    |

### Database password

On first run, the scripts create a `.env` file in the repository root with a random database password. To choose your own password, or if you run `docker-compose` directly, copy `.env.example` to `.env` and set `SMARTSTORE_DB_PASSWORD` first. Without a password, the containers do not start. Keep `.env` private.

Enter these values in the Smartstore installer, together with the password from `.env`:

| Database   | Server | User          |
| ---------- | ------ | ------------- |
| MySQL      | `db`   | `root`        |
| PostgreSQL | `db`   | `super_admin` |
| SQL Server | `db`   | `sa`          |

### Accessing the database from the host

The database port is not published. To connect with a database tool, create a `docker-compose.override.yml` in the repository root that binds the port to the local machine only. Example for MySQL:

```yaml
services:
  db:
    ports:
      - "127.0.0.1:3307:3306"
```

Use `127.0.0.1:5432:5432` for PostgreSQL and `127.0.0.1:1434:1433` for SQL Server. The override file is loaded automatically for MySQL only. For the other databases, pass it explicitly:

```bash
docker-compose -f docker-compose.postgres.yml -f docker-compose.override.yml up -d
```

### Securing existing containers

Earlier versions published the database port on all network interfaces and used a publicly known default password. Changing `.env` does not change the password of an existing database. If you created your containers with an earlier version:

1. Change the password of the database superuser within the database. For MySQL, change both `root@'%'` and `root@localhost`.
2. Update the connection string in `App_Data/Tenants/Default/Settings.txt` and restart the web container.
3. Set the same password in `.env`.
4. Run the compose script again to recreate the containers without the published database port.

If the database port was reachable from an untrusted network, also check the administrator accounts and renew stored credentials such as API keys and SMTP passwords.
