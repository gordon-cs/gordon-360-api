using Gordon360.Authorization;
using Gordon360.Models.CCT.Context;
using Gordon360.Exceptions;
using Gordon360.Models.CCT;
using Gordon360.Models.ViewModels;
using Gordon360.Static.Names;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Gordon360.Extensions.System;
using Gordon360.Enums;
using System;
using Microsoft.EntityFrameworkCore;
using Gordon360.Utilities;
using Microsoft.Graph;
using System.IO;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Graph.TermStore;


namespace Gordon360.Services;


/// <summary>
/// Service Class that facilitates data transactions between the PosterController and the Poster database model.
/// </summary>
public class PosterService(CCTContext context, 
                            ISessionService sessionService, 
                            IMembershipService membershipService, 
                            IWebHostEnvironment webHostEnvironment,
                            ServerUtils serverUtils) : IPosterService
{
    /// <summary>
    /// Gets every poster, in any status and whether or not it has expired.
    /// The other queries in this service filter this list.
    /// </summary>
    public IEnumerable<PosterViewModel> GetPosters() {
        return context.Poster.Include(p => p.Status).Select(p => (PosterViewModel)p);
    }

    /// <summary>
    /// Gets the posters in the public feed: Visible (approved), past their VisibleDate and not expired.
    /// Sorted by priority, then soonest expiration.
    /// </summary>
    public IEnumerable<PosterViewModel> GetCurrentPosters()
    {
        return GetPosters()
            .Where(p => p.ExpirationDate > DateTime.Now && p.Status == Poster_Status.VISIBLE && p.VisibleDate < DateTime.Now)
            .OrderByDescending(p => p.Priority)
            .ThenBy(p => p.ExpirationDate);
    }

    /// <summary>
    /// Gets posters awaiting review, excluding ones that have already expired
    /// (an expired poster could never be shown, so there is nothing to review).
    /// </summary>
    public IEnumerable<PosterViewModel> GetPendingPosters()
    {
        return context.Poster
            .Include(p => p.Status)
            .Where(p => p.Status.Status == Poster_Status.PENDING && p.ExpirationDate > DateTime.Now)
            .OrderBy(p => p.VisibleDate)
            .AsEnumerable()
            .Select(p => (PosterViewModel)p);
    }

    /// <summary>
    /// Approves a pending poster by changing its status to Visible.
    /// </summary>
    /// <exception cref="ResourceNotFoundException">The poster does not exist</exception>
    /// <exception cref="InvalidOperationException">The poster is not pending, or has expired</exception>
    public async Task<PosterViewModel> ApprovePosterAsync(int posterID)
    {
        var poster = await GetPendingPosterForReviewAsync(posterID, "approved");

        if (poster.ExpirationDate <= DateTime.Now)
            throw new InvalidOperationException("Expired posters cannot be approved.");

        poster.StatusID = await GetStatusIDAsync(Poster_Status.VISIBLE);
        await context.SaveChangesAsync();

        return GetPosterByID(posterID);
    }

    /// <summary>
    /// Rejects a pending poster by changing its status to Denied.
    /// </summary>
    /// <exception cref="ResourceNotFoundException">The poster does not exist</exception>
    /// <exception cref="InvalidOperationException">The poster is not pending</exception>
    public async Task<PosterViewModel> RejectPosterAsync(int posterID)
    {
        var poster = await GetPendingPosterForReviewAsync(posterID, "rejected");

        poster.StatusID = await GetStatusIDAsync(Poster_Status.DENIED);
        await context.SaveChangesAsync();

        return GetPosterByID(posterID);
    }

    /// <summary>
    /// Loads a poster and checks that it is still awaiting review.
    /// </summary>
    /// <param name="posterID">The poster's ID</param>
    /// <param name="action">"approved" or "rejected", used only in the error message</param>
    /// <exception cref="ResourceNotFoundException">The poster does not exist</exception>
    /// <exception cref="InvalidOperationException">The poster is not Pending Approval</exception>
    private async Task<Poster> GetPendingPosterForReviewAsync(int posterID, string action)
    {
        var poster = await context.Poster
            .Include(p => p.Status)
            .FirstOrDefaultAsync(p => p.ID == posterID)
            ?? throw new ResourceNotFoundException { ExceptionMessage = $"Poster with ID: {posterID} not found" };

        if (poster.Status?.Status != Poster_Status.PENDING)
            throw new InvalidOperationException(
                $"Only pending posters can be {action}. Poster {posterID} is '{poster.Status?.Status}'.");

        return poster;
    }

    /// <summary>
    /// Looks up the ID of a row in the PosterStatus table by its name.
    /// </summary>
    /// <param name="statusName">A status name, one of the <see cref="Poster_Status"/> constants</param>
    /// <exception cref="Exception">The status row is missing from the PosterStatus table</exception>
    private async Task<int> GetStatusIDAsync(string statusName)
    {
        var status = await context.PosterStatus.FirstOrDefaultAsync(ps => ps.Status == statusName)
            ?? throw new Exception($"Poster status '{statusName}' was not found in the PosterStatus table.");
        return status.ID;
    }

    /// <summary>
    /// Gets the current feed posters (same rules as <see cref="GetCurrentPosters"/>) for one club.
    /// </summary>
    /// <param name="activityCode">The club's activity code</param>
    public IEnumerable<PosterViewModel> GetCurrentPostersByActivityCode(string activityCode)
    {
        return GetPosters()
            .Where(p => p.ExpirationDate > DateTime.Now 
            && p.Status == Poster_Status.VISIBLE 
            && p.VisibleDate < DateTime.Now 
            && p.ClubCode == activityCode)
            .OrderByDescending(p => p.Priority)
            .ThenBy(p => p.ExpirationDate);
    }

    /// <summary>
    /// Gets the current feed posters for the clubs the user belongs to in the current session.
    /// Returns nothing for a user with no club memberships; this could later be changed to return
    /// all current posters with the user's clubs first.
    /// </summary>
    /// <param name="username">The user's AD username</param>
    public IEnumerable<PosterViewModel> GetPersonalizedPostersByUsername(string username)
    {
        var currentSessionCode = sessionService.GetCurrentSession().SessionCode;
        var currentMembershipCodes = membershipService.GetMemberships(username: username, sessionCode: currentSessionCode)
            .Select(m => m.ActivityCode);

        var res = GetCurrentPosters().Where(p => currentMembershipCodes.Contains(p.ClubCode));
   
        return res;
    }

    /// <summary>
    /// Gets the names of all rows in the PosterStatus table.
    /// </summary>
    public IEnumerable<string> GetPosterStatuses()
    {
        return context.PosterStatus.Select(ps => ps.Status).AsEnumerable();
    }

    /// <summary>
    /// Gets every poster for one club, in any status and whether or not it has expired.
    /// </summary>
    /// <param name="activityCode">The club's activity code</param>
    public IEnumerable<PosterViewModel> GetPostersByActivityCode(string activityCode)
    {
        return GetPosters().Where(p => p.ClubCode == activityCode);
    }

    /// <summary>
    /// Gets a single poster by ID, in any status.
    /// </summary>
    /// <param name="posterID">The poster's ID</param>
    /// <returns>The poster, or null if no poster has that ID</returns>
    public PosterViewModel GetPosterByID(int posterID)
    {
        return GetPosters().Where(p => p.ID == posterID).FirstOrDefault();
    }

    /// <summary>
    /// Creates a poster in status Pending Approval. Saves its image (a base64 data URL in
    /// ImagePath) to disk and stores the image's public URL in the poster's ImagePath.
    /// </summary>
    /// <param name="newPoster">The uploaded poster</param>
    /// <returns>The created poster</returns>
    public async Task<PosterViewModel> PostPosterAsync(PosterUploadViewModel newPoster)
    {
        var poster = newPoster.ToPoster();

        // Every new poster must be reviewed before it is shown
        poster.StatusID = await GetStatusIDAsync(Poster_Status.PENDING);

        // Process the uploaded image
        var (extension, format, data) = ImageUtils.GetImageFormat(newPoster.ImagePath);
        var filename = $"{Guid.NewGuid().ToString("N")}.{extension}";
        var imagePath = GetImagePath(filename);
        var url = GetImageURL(filename);

        poster.ImagePath = url;
        ImageUtils.UploadImage(imagePath, data, format);

        // Save poster to database
        context.Poster.Add(poster);
        await context.SaveChangesAsync();

        return GetPosterByID(poster.ID);
    }

    /// <summary>
    /// Updates a poster's title, description and dates. If ImagePath holds a new base64 data URL,
    /// the old image file is deleted and the new one saved. The poster's status is not changed.
    /// </summary>
    /// <param name="posterID">The poster's ID</param>
    /// <param name="updatedPoster">The new values</param>
    /// <exception cref="ResourceNotFoundException">The poster does not exist</exception>
    public async Task<PosterViewModel> UpdatePosterAsync(int posterID, PosterPatchViewModel updatedPoster)


    {
        var poster = context.Poster.Find(posterID);
        if (poster == null) throw new ResourceNotFoundException
        { ExceptionMessage = $"Poster with ID: {posterID} not found" };

        poster.Title = updatedPoster.Title;
        poster.Description = updatedPoster.Description;
        poster.VisibleDate = updatedPoster.VisibleDate;
        poster.ExpirationDate = updatedPoster.ExpirationDate;

 

        if (updatedPoster.ImagePath is not null && updatedPoster.ImagePath.StartsWith("data:image"))
        {
            var (extension, format, data) = ImageUtils.GetImageFormat(updatedPoster.ImagePath);

            string? imagePath = null;

            if (poster.ImagePath is not null)
            {
                var oldImagePath = GetImagePath(Path.GetFileName(poster.ImagePath));
                ImageUtils.DeleteImage(oldImagePath);
            }

            var filename = $"{Guid.NewGuid():N}.{extension}";
            poster.ImagePath = GetImageURL(filename);
            imagePath = GetImagePath(filename);
            ImageUtils.UploadImage(imagePath, data, format);
        }
  

        await context.SaveChangesAsync();

        return poster;
    }

    /// <summary>
    /// Gets the file path on disk for a poster image, creating the images folder if needed.
    /// </summary>
    private string GetImagePath(string filename)
    {
        var directoryPath = Path.Combine(webHostEnvironment.ContentRootPath, "browseable", "uploads", "posters", "images");

        if (!System.IO.Directory.Exists(directoryPath))
        {
            System.IO.Directory.CreateDirectory(directoryPath);
        }

        return Path.Combine(directoryPath, filename);
    }


    /// <summary>
    /// Builds the public URL of a poster image from this server's own address,
    /// e.g. https://localhost:51631/browseable/uploads/posters/images/&lt;file&gt; in Development.
    /// </summary>
    private string GetImageURL(string filename)
    {
        var serverAddress = serverUtils.GetAddress();
        if (serverAddress is not string) throw new Exception("Could not upload poster: Server Address is null");

        if (serverAddress.Contains("localhost"))
        {
            // During development, if the UI is on a different machine than the API, you might need to
            // change the line below from serverAddress += "/"; to serverAddress = "";
            serverAddress += "/";
        }
        var url = $"{serverAddress}browseable/uploads/posters/images/{filename}";
        return url;
    }


    /// <summary>
    /// Permanently deletes a poster's database row and its image file.
    /// (The UI hides posters with <see cref="HidePosterAsync"/> instead.)
    /// </summary>
    /// <param name="posterID">The poster's ID</param>
    /// <exception cref="ResourceNotFoundException">The poster does not exist</exception>
    public async Task<PosterViewModel> DeletePosterAsync(int posterID)
    {
        var poster = await context.Poster
            .Include(p => p.Status)
            .FirstOrDefaultAsync(p => p.ID == posterID);

        if (poster == null)
            throw new ResourceNotFoundException { ExceptionMessage = $"Poster with ID: {posterID} not found" };

        if (!string.IsNullOrEmpty(poster.ImagePath))
        {
            var imagePath = GetImagePath(Path.GetFileName(poster.ImagePath));
            ImageUtils.DeleteImage(imagePath);
        }

        context.Poster.Remove(poster);
        await context.SaveChangesAsync();

        return (PosterViewModel)poster;
    }

    /// <summary>
    /// Hides ("deletes" in the UI) a poster by setting its status to Invisible.
    /// Works from any status, so a pending poster hidden by its club also leaves the review queue.
    /// The original ExpirationDate is kept.
    /// </summary>
    /// <param name="posterID">The poster's ID</param>
    /// <exception cref="ResourceNotFoundException">The poster does not exist</exception>
    public async Task<PosterViewModel> HidePosterAsync(int posterID)
    {
        var poster = await context.Poster
            .FirstOrDefaultAsync(p => p.ID == posterID)
            ?? throw new ResourceNotFoundException { ExceptionMessage = $"Poster with ID: {posterID} not found" };

        poster.StatusID = await GetStatusIDAsync(Poster_Status.INVISIBLE);
        await context.SaveChangesAsync();

        return GetPosterByID(posterID);
    }




}
