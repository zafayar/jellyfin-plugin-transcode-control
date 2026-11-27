using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Net;
using System.Net.Mime;
using Jellyfin.Plugin.TranscodeControl.Api.Models;
using Jellyfin.Plugin.TranscodeControl.Policy;
using Jellyfin.Plugin.TranscodeControl.Services;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.TranscodeControl.Api;

/// <summary>
/// Administrative endpoints for the Transcode Control plugin.
/// </summary>
[ApiController]
[Route("TranscodeControl")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class TranscodeControlController : ControllerBase
{
    private readonly TranscodePolicyService _policy;
    private readonly PlaybackContextFactory _contextFactory;
    private readonly IUserManager _userManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="TranscodeControlController"/> class.
    /// </summary>
    /// <param name="policy">The policy service.</param>
    /// <param name="contextFactory">The context factory.</param>
    /// <param name="userManager">The user manager.</param>
    public TranscodeControlController(TranscodePolicyService policy, PlaybackContextFactory contextFactory, IUserManager userManager)
    {
        _policy = policy;
        _contextFactory = contextFactory;
        _userManager = userManager;
    }

    /// <summary>
    /// Evaluates the saved rules for a hypothetical playback without starting one.
    /// </summary>
    /// <param name="request">The simulation request.</param>
    /// <returns>The decision for each media source of the item.</returns>
    /// <response code="200">Simulation result.</response>
    /// <response code="400">Invalid IP address.</response>
    [HttpPost("Simulate")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<SimulationResult> Simulate([FromBody, Required] SimulationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        IPAddress? ip = null;
        if (!string.IsNullOrWhiteSpace(request.IpAddress) && !IPAddress.TryParse(request.IpAddress.Trim(), out ip))
        {
            return BadRequest($"'{request.IpAddress}' is not a valid IP address.");
        }

        var user = request.UserId is Guid userId ? _userManager.GetUserById(userId) : null;
        var requester = new PlaybackRequester(ip, user?.Id ?? Guid.Empty, user?.Username, request.Client, request.Client, null);
        var item = request.ItemId is Guid itemId ? _contextFactory.GetItem(itemId) : null;
        var staticSources = item is null ? [] : _contextFactory.GetStaticMediaSources(item);

        // Without an item (or sources) evaluate once with only the requester details.
        MediaSourceInfo?[] sources = staticSources.Count > 0 ? [.. staticSources] : [null];

        var results = sources.Select(source =>
        {
            var context = _contextFactory.Create(requester, item, source);
            var decision = _policy.Evaluate(context);
            return new SimulatedSource
            {
                MediaSourceName = source?.Name,
                IsLocal = context.IsLocal,
                MediaKind = context.MediaKind,
                SizeMb = context.SizeBytes is long size ? Math.Round(size / 1024d / 1024d, 1) : null,
                BitrateMbps = context.BitrateBps is int bitrate ? Math.Round(bitrate / 1_000_000d, 2) : null,
                VideoHeight = context.VideoHeight,
                VideoCodec = context.VideoCodec,
                MatchedRule = decision.MatchedRule?.Name,
                Action = decision.Action,
                MaxAllowed = decision.MaxAllowedKind,
                BitrateCapMbps = decision.BitrateCapBps is int cap ? cap / 1_000_000d : null,
                Explanation = decision.Explanation,
                Rules = decision.Candidates.Select(c => new SimulatedRule
                {
                    Position = c.Position + 1,
                    Name = c.Rule.Name,
                    Priority = c.Rule.Priority,
                    Specificity = c.Specificity.ToString(),
                    Action = c.Rule.Action,
                    Matched = c.Matched,
                    IsWinner = ReferenceEquals(c.Rule, decision.MatchedRule),
                    FailedCondition = c.FailedCondition,
                }).ToArray(),
            };
        }).ToArray();

        return new SimulationResult { ItemName = item?.Name, Sources = results };
    }

    /// <summary>
    /// Validates a list of IP addresses / CIDR ranges.
    /// </summary>
    /// <param name="value">The list to validate.</param>
    /// <returns>The entries that could not be parsed.</returns>
    [HttpGet("ValidateIpRanges")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<string>> ValidateIpRanges([FromQuery] string? value)
    {
        IpRangeMatcher.Parse(value, out var invalid);
        return Ok(invalid);
    }
}
