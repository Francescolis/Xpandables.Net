WebApplicationBuilder builder = WebApplication.CreateSlimBuilder(args);
builder.Services.AddXSocialApiValidators();
WebApplication app = builder.Build();
await app.RunAsync().ConfigureAwait(false);

public partial class Program;
