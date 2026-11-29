using CodeSail.Api.Extensions;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
builder.AddCodeSail();

WebApplication app = builder.Build();
app.UseCodeSail();
app.Run();

public partial class Program;
