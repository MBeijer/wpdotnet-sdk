<img src="https://upload.wikimedia.org/wikipedia/commons/thumb/2/20/WordPress_logo.svg/2000px-WordPress_logo.svg.png" width="400" style="display: block;margin-left: auto;margin-right: auto;"/>

# WordPress on .NET 11

This fork builds WordPress and the shared Bedrock dependencies into .NET assemblies.
Each site supplies its own host, plugins, themes and configuration.

## Install from private NuGet

Follow the [PeachPie feed setup](https://github.com/MBeijer/peachpie/blob/dev/README.md#install-this-fork)
in your site repository. Use the WordPress Jenkins **tag** build's `package-version.txt` as
`SDK_VERSION` in the following command. If the site compiles PHP, pin
`Peachpie.NET.Sdk` in the site's `global.json` to the **PeachPie** version printed
by the same job. The two packages have independent versions.

```sh
dotnet add package PeachPied.WordPress.AspNetCore --version SDK_VERSION
```

Sites that compile Composer content can reference
`PeachPied.WordPress.Build.Content` with `PrivateAssets="all"` from the .NET
project in `wp-content/`. Reference `PeachPied.WordPress` at the same release
with `ExcludeAssets="contentFiles"` in that project. The tool reads the site's
Composer installation and writes a module manifest and assemblies under
`WordPress.Modules/`. The server should reference the core and bridge packages
directly to receive their content files.

## Building the SDK from source

Use Git, Composer 2 and the .NET 11 SDK. Run these commands from the `dev` checkout. WordPress and the shared Bedrock
libraries install under `wordpress/`. Each website manages its own plugins
and themes through its own Composer manifest.

```sh
composer install --no-autoloader --ignore-platform-req=php
dotnet build wpdotnet-sdk.sln -m:1
```

Keep `--no-autoloader` on SDK installs and updates. PeachPie compiles the
libraries with WordPress. Generating a second Composer loader in core can
bind a plugin to a different loader from the one it registers at runtime.

The SDK restores the PeachPie compiler, runtime and libraries from PreagonalNET.
`global.json` pins the compiler version, and `NuGet.Config` maps the fork's
packages to the private feed. The three upstream PeachPie dependencies and
other public packages restore from nuget.org. When building from a parent
solution, use the same source mapping and SDK pin at the solution root.

For local compiler development, clone the [PeachPie fork](https://github.com/MBeijer/peachpie)
into the ignored `peachpie/` directory and build with `-p:UsePeachpieSource=true`.
The build uses the Release compiler even for Debug applications. Docker excludes
the local checkout, and CI always uses published packages.

Run Composer normally in each site repository so its plugins get an autoloader.

## Jenkins and Renovate

Create a Multibranch Pipeline with the root `Jenkinsfile`. Enable branch and
tag discovery and configure the build strategy to run new numeric tags. The
`master` agent needs Git, Bash and curl. The `amd64` agent needs Git and Docker
with BuildKit. Install Docker Pipeline, Pipeline Utility Steps, xUnit, Email
Extension and Discord Notifier. Use the same Jenkins script approvals as
Eevul.Common for stopping older builds.

Configure `MBEIJER_GITHUB_TOKEN` and `EEVULNET_NUGET_TOKEN` as Jenkins secret
text credentials. Use the Jenkins username and password credential
`registry-eevulnet` to pull the private Composer image from `packages.home.eevul.net`.
Supply `GS2EMU_WEBHOOK` through Jenkins. Keep credentials
available only to trusted jobs. The GitHub token needs permission to create
tags on this repository.

The Dockerfile installs the locked WordPress and Bedrock dependencies with
Composer before compiling the solution with .NET 11. The Docker host and
Renovate need read access to `packages.home.eevul.net`. Enable Renovate on
`dev` in both forks so it can track Docker image digests and package versions.

Publish the PeachPie release to PreagonalNET before updating the
`Peachpie.NET.Sdk` pin in `global.json`. Successful `dev` builds create tags starting at `7.2.0`, then increment
the patch. A `main` release increments the minor version and resets the patch.
Only successful numeric tag jobs publish to PreagonalNET. Jenkins archives
`package-version.txt`, the packages and test reports.

To build and test locally with Docker, run

```sh
docker build --platform linux/amd64 -t wpdotnet-local .
docker run --rm --platform linux/amd64 wpdotnet-local dotnet test tests/Build.Plugin.Tests -c Release --no-build
```

## Navigate to PHP from C# and PHP in Rider

Build the site once to generate the module manifest. C# projects that import
the site's module references need them during design-time assembly resolution
as well as compilation. In a site using `ReferenceWordPressModules`, add this
target to the site's top-level `Directory.Build.targets`.

```xml
<Project>
  <!-- Rider can stop at assembly resolution without running CoreCompile.
       Resolve the same module manifest as the compiler, once per design-time build. -->
  <Target Name="ResolveSiteModulesForEditor" BeforeTargets="ResolveAssemblyReferences"
          Condition="'$(DesignTimeBuild)' == 'true' and '$(MSBuildProjectExtension)' == '.csproj'
                     and '@(ProjectReference->WithMetadataValue('OutputItemType', '_WordPressContent'))' != ''"
          DependsOnTargets="ReferenceWordPressModules" />
</Project>
```

For Rider 2026.3 on macOS, run `bash tools/PeachPied.WordPress.Rider/install.sh`
with Python 3 and the .NET SDK on your PATH, then restart Rider. Set `RIDER_APP`
and `RIDER_CONFIG` for a different app or profile location. The installer runs
the navigation tests, installs the extension, and registers a local update
repository under `peachpied-repository` in the profile. Rerun the script after
pulling an extension update to refresh the local package.

The C# navigation provider targets Rider's .NET 10 backend. It reads the
compiled type's PHP source path and looks up the declaration in the checkout.

For PHP navigation, restore the solution so the project dependency graph is
available. Rider starts a background .NET parser when the project opens and
refreshes the index after saved source or project changes. PHP navigation
works independently of site compilation. Keep `dotnet` on Rider's PATH and
the corresponding PHP sources on disk. Check Rider's log for
`Indexed ... PHP sources` to confirm that indexing finished.

Go to Declaration uses namespaces, imports, and project references to resolve
classes, functions and methods. It follows base classes and traits. For a
receiver whose type is only known at runtime, Rider may offer multiple
matching method declarations from visible projects.

To uninstall, remove the extension and its local repository in Rider's
Plugins settings, then remove the profile's `peachpied-repository` directory.

## How to add WordPress into your ASP.NET Core app

Use WordPress as [ASP.NET Core Middleware](https://docs.microsoft.com/en-us/aspnet/core/fundamentals/middleware/).

1. Add a package reference to `PeachPied.WordPress.AspNetCore` (Pre-Release)
2. Add WordPress as middleware within your `Configure` startup method:

```C#
public class Startup
{
    public void Configure(IApplicationBuilder app)
    {
        // ...
        app.UseWordPress();
        // ...
    }
}
```

## Configuration

### appsettings.json

WordPress on .NET can be configured using the standard [`appsettings.json`](https://docs.microsoft.com/en-us/aspnet/core/fundamentals/configuration/), you are no longer editing the `wp-config.php` source file.

```json
{
  "WordPress": {
    "dbhost":        "localhost",

    "dbuser":        "wordpress",
    "dbname":        "wordpress",
    "dbTablePrefix": "wp_",
    "siteUrl":       "",
    "homeUrl":       "",
    "constants": {
    }
  }
}
```

Supply `WordPress__DbPassword` through the host's secret provider. Configure unique
keys and salts per site under `WordPress__Salt`, for example `WordPress__Salt__AuthKey`.
WordPress stores generated values for missing keys and salts in its database.
Changing existing keys or salts invalidates active login cookies.

Note: WordPress expects the MySql database to be running, with the database `dbname` (`wordpress` by default) already created. Any of the configuration values can be omitted to use the default value.

### ConfigureServices method

The service can be configured using `AddWordPress` configuration method. First argument is a callback providing options to be modified.

```C#
public class Startup
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddWordPress(options =>
        {
            options.DbHost = "localhost";
            options.DbName = "wordpress";
            // ...
        });
    }
}
```

The options object is already initialized with default values and with `appsettings.json` configuration.

WordPress reuses MySQL connections by default. Each request releases its
connection when it finishes. MySqlConnector resets the session before the next
request uses it. To open a fresh connection for each request, set
`WordPress:EnableDbConnectionPooling` to `false` in configuration or set
`options.EnableDbConnectionPooling = false` in `AddWordPress`. This setting
does not cache query results or pages.

### Request caching and database reads

`AddWordPress` decorates the scoped `IWpApp` with `CachedWpApp` from
`PeachPied.WordPress.Standard`. Inject `IWpApp` into C# themes to reuse eligible
theme URLs, options and attachment, term and comment metadata within a request.
The decorator and WordPress share one scoped `IWpAppCache`, backed by a
dedicated `IMemoryCache` with a 256-entry limit. Its contents expire when the
request ends.

By default, the SDK wraps the built-in WordPress object cache when the bridge
starts on a single-site installation. Reads through `wp_cache_get` and
`wp_cache_get_multiple` can reuse raw values from either PHP or C#. This includes
options, metadata and query data. WordPress still runs its filters, validates
query salts and handles misses. A read can still reach the database when
WordPress has no entry. The SDK leaves object cloning to WordPress, copies
arrays on read and invalidates entries on writes, forced reads and flushes.
External object caches and multisite installations keep their own cache.

Set `WordPress:EnableSharedObjectCache` to `false` to disable the object cache
wrapper. The scoped C# decorator and the separate query and priming settings
remain available. Calls that issue SQL directly through `wpdb` bypass the
object cache.

On single-site installations, `WordPress:EnablePostPriming` defaults to
`true`. WordPress batches post, metadata and term reads for anonymous
front-end GET requests. The first successful visit supplies lookup keys
for the next visit to that host and path. Subsequent visits keep the keys
used on both of the last two visits. WordPress reads fresh values into its
request-local cache, including on forced reloads.

For term and comment metadata, the SDK remembers IDs from batches
WordPress queues after the first batch of each type. On a repeat visit
it adds those IDs to the WordPress lazy loader before the first read.
WordPress fetches metadata only when requested. A page that queues just
one batch per type supplies no additional IDs for the next visit.

For repeated single-post queries by slug, the SDK remembers up to 32
lookup keys per path. It combines matching published-post ID lookups
with the same post type and sort order in one database call. IDs and
misses live only for that request and expire when WordPress changes
the posts cache timestamp. Additional conditions, pagination counts,
custom database implementations or SQL filters keep the normal query path.

For recurring empty post lists, the SDK remembers up to 16 post type
names per path. When at least two types recur, one database call checks
whether any posts of those types exist, regardless of status. WordPress
still runs the original list query for any type with rows. Empty results
expire at the end of the request or when the posts cache timestamp changes.

`WordPress:EnableOptionPriming` is opt-in. It batches option names for
the current path and falls back to names observed on consecutive visits
to the same host. When two consecutive samples for a path contain the
same set of at least two option names, the SDK pauses observation for
30 seconds. WordPress still reads fresh values for each request, runs
filters and loads any additional options on demand.

Requests with query strings, authorization headers or
authenticated ASP.NET identities can use the public option fallback but
do not contribute observations or use path-specific hints.

Requests with cookies prefer existing public hints. When these are missing,
the SDK keeps separate observations for the same cookie header, host and
path. It only records them after WordPress establishes an anonymous user.
The history uses a process-keyed digest of the cookie header. It stores
neither the header itself nor database results. Observations expire after
five minutes without a successful refresh. Each lookup group has separate
limits of 128 public and 64 cookie-specific entries, with up to 64 object
IDs or 512 option names per observation.

## Possible Use Cases

- **Improve performance**: compiled code is fast and also optimized by the .NET 'JITter' for your actual system. Additionally, the .NET performance profiler may be used to resolve bottlenecks.
- **Write plugins in C#**: plugin functionality can be implemented in a separate C# project and/or PHP plugins may use .NET libraries. Utilize .NET with all its advantages like sourceless distribution or type safe and compiled code, which is further optimized and checked for the actual platform.
- **Integrate WP into a .NET application**: drive the WordPress life cycle from a C# app, run within the Kestrel Web Server.
- **Sourceless distribution**: after the compilation, most of the source files are not needed. Some files contain meta-data (like plugins and themes) and should be kept in the output.
- **Take advantage** of the .NET runtime: JITted, secure and manageable platform.

## Prerequisites

- .NET 11 SDK and a MySQL server for the application
- Git and Composer 2 for source builds
