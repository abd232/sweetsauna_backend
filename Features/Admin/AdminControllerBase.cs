using backend.Features.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace backend.Features.Admin;

/// <summary>
/// Base class for every /api/admin/* controller: only a signed-in Admin who passed
/// 2FA can call them (policy in Features/Auth/AuthSetup.cs). Everyone else gets 401 / 403.
/// </summary>
[ApiController]
[Authorize(Policy = AuthSetup.AdminPolicy)]
public abstract class AdminControllerBase : ControllerBase;
