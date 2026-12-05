using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace App.API.Hubs;

[Authorize]
public sealed class TelemetryHub : Hub;
