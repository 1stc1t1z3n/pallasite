using System.Net;

namespace Pallasite.API.Core.Models;

public record struct CoreHost(IPAddress Ip, ushort Port);