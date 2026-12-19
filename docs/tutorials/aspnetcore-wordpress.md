# ASP.NET Core with WordPress

*WpDotNet* is a package made primarily to be used as a part of an ASP.NET Core application. Its possible uses are:

- Running WordPress on ASP.NET Core, without PHP, or any source files on the server.
- Adding WordPress as a frontend to an existing ASP.NET Core application.
- Combining WordPress and MVC or Razor views.
- Extending WordPress with plugins in C#.

## Create and deploy an ASP.NET Core Web application with WordPress

1. Create an empty ASP.NET Core web application targeting .NET 11.

2. Configure [the private NuGet feed](https://github.com/MBeijer/peachpie/blob/dev/README.md#install-this-fork).

3. Add a reference to **PeachPied.WordPress.AspNetCore** at the exact version published by the SDK Jenkins job.

4. Register the services and middleware in `Program.cs`.

    ```csharp
    using PeachPied.WordPress.AspNetCore;

    var builder = WebApplication.CreateBuilder(args);
    builder.Services.AddWordPress();
    var app = builder.Build();
    app.UseWordPress();
    app.Run();
    ```

5. Prepare the MySQL server. Make sure you have MySQL server running:

    - MySQL server is installed and running. It is up to you whether to install it locally, run it in a virtualized environment, such as Docker, or elsewhere.

    Set `MYSQL_ROOT_PASSWORD` in your environment before starting the local database with Docker.
    ```shell
    docker run -e MYSQL_ROOT_PASSWORD -e MYSQL_DATABASE=wordpress -p 127.0.0.1:3306:3306 -d mysql:latest
    ```

    - A database is created. It can be an empty database or a duplicate of an existing database with WordPress.
    - Ensure you have a valid username, password, and server address.

6. Set `WordPress__DbPassword` using your secret provider. Open the *appsettings.json* file and add the following section:

    ```json
    {
    "WordPress": {
        "dbhost": "localhost",
        "dbuser": "root",
        "dbname": "wordpress"
    }
    }

    ```

7. Run the application. Hit `F5` or press the **Start** button in Visual Studio.

8. Deploy the application using the *Publish* wizard. Right click the project, select **Publish**, and follow the instructions.

    ![deploy the application to cloud](img/publish.png)
