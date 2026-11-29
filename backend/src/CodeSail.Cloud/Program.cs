using CodeSail.Api.Extensions;
using Npgsql;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddCodeSail(connectionString => NpgsqlDataSource.Create(connectionString));

WebApplication app = builder.Build();
app.UseCodeSail();
app.Run();
