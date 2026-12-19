<img src="https://upload.wikimedia.org/wikipedia/commons/thumb/2/20/WordPress_logo.svg/2000px-WordPress_logo.svg.png" width="400" style="display: block;margin-left: auto;margin-right: auto;"/>

# WordPress on .NET 11

This fork builds WordPress and the shared Bedrock dependencies into .NET assemblies.
Each site supplies its own host, plugins, themes and configuration.

## Install from private NuGet

Follow the [PeachPie feed setup](https://github.com/MBeijer/peachpie/blob/dev/README.md#install-this-fork)
in your site repository. Use the WordPress Jenkins build's `package-version.txt` as
`SDK_VERSION` in the following command. If the site compiles PHP, pin
`Peachpie.NET.Sdk` in the site's `global.json` to the **PeachPie** version printed
by the same job. The two packages have independent versions.

```sh
dotnet add package PeachPied.WordPress.AspNetCore --version SDK_VERSION
```

## Building the SDK from source

Use Git, Composer 2 and the .NET 11 SDK. Run these commands from the `dev` checkout. WordPress and the shared Bedrock
libraries install under `wordpress/`. Each website manages its own plugins
and themes through its own Composer manifest.

```sh
git submodule update --init peachpie
composer install --no-autoloader --ignore-platform-req=php
dotnet build wpdotnet-sdk.sln -m:1
```

Keep `--no-autoloader` on SDK installs and updates. PeachPie compiles the
libraries with WordPress. Generating a second Composer loader in core can
bind a plugin to a different loader from the one it registers at runtime.

The source build uses the public MSBuild SDK in `global.json` to bootstrap
the compiler from the pinned PeachPie submodule. The submodule tracks `dev`.
Commit its updated revision after verifying a compiler upgrade. Run Composer
normally in the separate site repository so its plugins get an autoloader.

## Jenkins and Renovate

Create a Multibranch Pipeline on the `master` agent label with the root
`Jenkinsfile`, Git, Bash, Docker Pipeline and the secret text credential
`EEVULNET_NUGET_TOKEN`. Use a trusted job for publishing. Build the pinned
[PeachPie commit](peachpie) in Jenkins first so the matching dependencies
are available on PreagonalNET. Only successful `dev` builds outside pull
requests and tags push packages. Jenkins archives the version, packages
and test reports. To reproduce the package build locally after Composer,
use an empty `artifacts/packages` directory and run

```sh
bash ci/packages.sh "$(bash ci/version.sh)" "$(bash peachpie/ci/version.sh)"
```

Enable Renovate for both forks and make sure it reads the configuration
on `dev`. Each repository updates its own dependencies.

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

## Possible Use Cases

- **Improve performance**: compiled code is fast and also optimized by the .NET 'JITter' for your actual system. Additionally, the .NET performance profiler may be used to resolve bottlenecks.
- **Write plugins in C#**: plugin functionality can be implemented in a separate C# project and/or PHP plugins may use .NET libraries. Utilize .NET with all its advantages like sourceless distribution or type safe and compiled code, which is further optimized and checked for the actual platform.
- **Integrate WP into a .NET application**: drive the WordPress life cycle from a C# app, run within the Kestrel Web Server.
- **Sourceless distribution**: after the compilation, most of the source files are not needed. Some files contain meta-data (like plugins and themes) and should be kept in the output.
- **Take advantage** of the .NET runtime: JITted, secure and manageable platform.

## Prerequisites

- .NET 11 SDK and a MySQL server for the application
- Git and Composer 2 for source builds
