using Gordon360.Authorization;
using Gordon360.Exceptions;
using Gordon360.Models.CCT.Context;
using Gordon360.Models.ViewModels;
using Gordon360.Models.ViewModels.RecIM;
using Gordon360.Services;
using Gordon360.Services.RecIM;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Gordon360.Controllers.Api;

[Route("api/[controller]")]
public class PostersController(IPosterService posterService) : GordonControllerBase
{
    /// <summary>
    /// Gets every poster in the database, in any status (including Pending Approval,
    /// Denied and Invisible) and whether or not it has expired.
    /// </summary>
    /// <returns>200 with all posters</returns>
    [HttpGet]
    [Route("all")]
    public ActionResult<IEnumerable<PosterViewModel>> GetPosters()
    {
        var res = posterService.GetPosters();
        return Ok(res);
    }

    /// <summary>
    /// Gets the posters in the public feed: status Visible (i.e. approved), already past
    /// their VisibleDate and not yet expired. Sorted by priority, then soonest expiration.
    /// Pending, denied and hidden posters are never included.
    /// </summary>
    /// <returns>200 with the current posters</returns>
    [AllowAnonymous]
    [HttpGet]
    [Route("")]
    public ActionResult<IEnumerable<PosterViewModel>> GetCurrentPosters()
    {
        var res = posterService.GetCurrentPosters();
        return Ok(res);
    }

    /// <summary>
    /// Gets the current feed posters (same rules as <see cref="GetCurrentPosters"/>)
    /// for one club or activity.
    /// </summary>
    /// <param name="activityCode">The club's activity code (ACT_CDE)</param>
    /// <returns>200 with the club's current posters</returns>
    [HttpGet]
    [Route("activity/{activityCode}")]
    public ActionResult<IEnumerable<PosterViewModel>> GetCurrentPostersByActivityCode(string activityCode)
    {
       var res = posterService.GetCurrentPostersByActivityCode(activityCode);
       return Ok(res);
    }

    /// <summary>
    /// Gets the current feed posters (same rules as <see cref="GetCurrentPosters"/>) for the
    /// clubs the user is a member of in the current session.
    /// </summary>
    /// <param name="username">The user's AD username</param>
    /// <returns>200 with the posters of the user's clubs</returns>
    [HttpGet]
    [Route("all/{username}")]
    public ActionResult<IEnumerable<PosterViewModel>> GetPersonalizedPosters(string username)
    {
        var res = posterService.GetPersonalizedPostersByUsername(username);
        return Ok(res);
    }

    /// <summary>
    /// Gets every poster for one club or activity, in any status and whether or not it has expired.
    /// </summary>
    /// <param name="activityCode">The club's activity code (ACT_CDE)</param>
    /// <returns>200 with all of the club's posters</returns>
    [HttpGet]
    [Route("all/activity/{activityCode}")]
    public ActionResult<IEnumerable<PosterViewModel>> GetActivityPosters(string activityCode)
    {
        var res = posterService.GetPostersByActivityCode(activityCode);
        return Ok(res);
    }

    /// <summary>
    /// Gets the names of all poster statuses in the PosterStatus table
    /// (e.g. Visible, Invisible, Pending Approval, Denied).
    /// </summary>
    /// <returns>200 with the status names</returns>
    [HttpGet]
    [Route("all/lookup")]
    public ActionResult<IEnumerable<string>> GetPosterStatuses()
    {
        var res = posterService.GetPosterStatuses();
        return Ok(res);
    }

    /// <summary>
    /// Gets the review queue: posters in status Pending Approval that have not yet expired,
    /// oldest VisibleDate first.
    /// Only poster reviewers (Faculty or Students) may access this endpoint.
    /// </summary>
    /// <returns>
    /// 200 with the pending posters;
    /// 403 if the user is not a poster reviewer
    /// </returns>
    [HttpGet]
    [Route("pending")]
    public IActionResult GetPendingPosters()
    {
        bool canReviewPosters = AuthUtils.GetGroups(User).CanReviewPosters();

        // Return 403 Forbidden if the user does not have reviewer permission.
        if (!canReviewPosters)
        {
            return Forbid();
        }

        // Return the list of posters awaiting approval.
        return Ok(posterService.GetPendingPosters());
    }


    /// <summary>
    /// Gets a single poster by ID, in any status.
    /// </summary>
    /// <param name="posterID">The poster's ID</param>
    /// <returns>200 with the poster, or an empty body if no poster has that ID</returns>
    [HttpGet]
    [Route("{posterID}")]
    public ActionResult<IEnumerable<PosterViewModel>> GetPosterByID(int posterID)
    {
        var res = posterService.GetPosterByID(posterID);
        return Ok(res);
    }

    /// <summary>
    /// Uploads a new poster. Its image (sent as a base64 data URL in ImagePath) is saved under
    /// browseable/uploads/posters/images. Every new poster starts as Pending Approval and only
    /// reaches the feed once a reviewer approves it.
    /// </summary>
    /// <param name="poster">The poster to create; ClubCode must be an existing activity code</param>
    /// <returns>201 with the poster as submitted, and a Location header for the new poster</returns>
    [HttpPost]
    [Route("")]
    public async Task<ActionResult<PosterViewModel>> CreatePoster(PosterUploadViewModel poster)
    {
        var newPoster = await posterService.PostPosterAsync(poster);
        return CreatedAtAction(nameof(GetPosterByID), new { posterID = newPoster.ID }, poster);
    }

    /// <summary>
    /// Edits a poster's title, description, visible date and expiration date. If ImagePath is a new
    /// base64 data URL, the old image file is replaced. The poster's status is never changed here;
    /// use the approve, reject or hide endpoints for that.
    /// </summary>
    /// <param name="posterID">The poster's ID</param>
    /// <param name="updatedPoster">The new values</param>
    /// <returns>201 with the updated poster</returns>
    [HttpPatch]
    [Route("{posterID}")]
    public async Task<ActionResult<PosterViewModel>> UpdatePoster(int posterID, [FromBody] PosterPatchViewModel updatedPoster)
    {
        var poster = await posterService.UpdatePosterAsync(posterID, updatedPoster);
        return CreatedAtAction(nameof(GetPosterByID), new { posterID = poster.ID }, poster);
    }

    /// <summary>
    /// Permanently deletes a poster: removes its database row and its image file.
    /// The UI's "Delete Poster" button does not use this; it calls the hide endpoint instead.
    /// </summary>
    /// <param name="posterID">The poster's ID</param>
    /// <returns>200 with the deleted poster</returns>
    [HttpDelete]
    [Route("{posterID}")]
    public async Task<ActionResult<PosterViewModel>> DeletePoster(int posterID)
    {
        var res = await posterService.DeletePosterAsync(posterID);
        return Ok(res);
    }

    /// <summary>
    /// Hides (the UI's "delete") a poster by setting its status to Invisible.
    /// Works from any status, so a pending poster hidden by its club also leaves the review queue.
    /// The poster's row, image and ExpirationDate are kept.
    /// </summary>
    /// <param name="posterID">The poster's ID</param>
    /// <returns>
    /// 200 with the hidden poster;
    /// 404 if no poster has that ID
    /// </returns>
    [HttpPost("hide/{posterID}")]
    public async Task<IActionResult> HidePoster(int posterID)
    {
        try
        {
            var result = await posterService.HidePosterAsync(posterID);
            return Ok(result);
        }
        catch (ResourceNotFoundException e)
        {
            return NotFound(e.ExceptionMessage);
        }
        catch (Exception e)
        {
            return StatusCode(500, e.Message);
        }
    }

    /// <summary>
    /// Approves a pending poster by setting its status to Visible, so it appears in the feed
    /// once its VisibleDate arrives.
    /// Only poster reviewers (Faculty or Students) may approve posters.
    /// </summary>
    /// <param name="posterID">The poster's ID</param>
    /// <returns>
    /// 200 with the approved poster;
    /// 403 if the user is not a poster reviewer;
    /// 404 if no poster has that ID;
    /// 409 (message as a JSON string) if the poster is not Pending Approval or has already expired
    /// </returns>
    [HttpPut]
    [Route("{posterID}/approve")]
    public async Task<IActionResult> ApprovePoster(int posterID)
    {
        bool canReviewPosters = AuthUtils.GetGroups(User).CanReviewPosters();

        // Return 403 Forbidden if the user does not have reviewer permission.
        if (!canReviewPosters)
        {
            return Forbid();
        }

        try
        {
            // Change the poster status to Visible.
            var result = await posterService.ApprovePosterAsync(posterID);

            // Return the updated poster.
            return Ok(result);
        }
        catch (ResourceNotFoundException e)
        {
            // Return 404 if the poster does not exist.
            return NotFound(e.ExceptionMessage);
        }
        catch (InvalidOperationException e)
        {
            // Return 409 if the poster cannot be approved in its current state.
            return Conflict(e.Message);
        }
        catch (Exception e)
        {
            // Return 500 if another error occurs.
            return StatusCode(500, e.Message);
        }
    }

    /// <summary>
    /// Rejects a pending poster by setting its status to Denied, so it never reaches the feed.
    /// Only poster reviewers (Faculty or Students) may reject posters.
    /// </summary>
    /// <param name="posterID">The poster's ID</param>
    /// <returns>
    /// 200 with the rejected poster;
    /// 403 if the user is not a poster reviewer;
    /// 404 if no poster has that ID;
    /// 409 (message as a JSON string) if the poster is not Pending Approval
    /// </returns>
    [HttpPut]
    [Route("{posterID}/reject")]
    public async Task<IActionResult> RejectPoster(int posterID)
    {
        bool canReviewPosters = AuthUtils.GetGroups(User).CanReviewPosters();

        // Return 403 Forbidden if the user does not have reviewer permission.
        if (!canReviewPosters)
        {
            return Forbid();
        }

        try
        {
            // Change the poster status to Denied.
            var result = await posterService.RejectPosterAsync(posterID);

            // Return the updated poster.
            return Ok(result);
        }
        catch (ResourceNotFoundException e)
        {
            // Return 404 if the poster does not exist.
            return NotFound(e.ExceptionMessage);
        }
        catch (InvalidOperationException e)
        {
            // Return 409 if the poster cannot be rejected in its current state.
            return Conflict(e.Message);
        }
        catch (Exception e)
        {
            // Return 500 if another error occurs.
            return StatusCode(500, e.Message);
        }
    }


}
