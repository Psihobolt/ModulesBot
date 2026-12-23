using Modules.MovieNight;
using Modules.Workout;

var builder = WebApplication.CreateBuilder(args);
builder.AddPlatform();
builder.AddModule<MovieNightModule>();
builder.AddModule<WorkoutModule>();
var app = builder.Build();
app.MapPlatform();
app.Run();

public partial class Program;   // для WebApplicationFactory
