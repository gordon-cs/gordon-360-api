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
    public IEnumerable<PosterViewModel> GetPosters() {
        return context.Poster.Include(p => p.Status).Select(p => (PosterViewModel)p);
    }

    public IEnumerable<PosterViewModel> GetCurrentPosters()
    {
        return GetPosters()
            .Where(p => p.ExpirationDate > DateTime.Now && p.Status == "Visible" && p.VisibleDate < DateTime.Now)
            .OrderByDescending(p => p.Priority)
            .ThenBy(p => p.ExpirationDate);
    }

    public IEnumerable<PosterViewModel> GetPendingPosters()
    {
        return GetPosters()
            .Where(p => p.Status == "Pending Approval")
            .OrderBy(p => p.VisibleDate);
    }

    /// <summary>
    /// Approves a pending poster by changing its status to Visible.
    /// </summary>
    public async Task<PosterViewModel> ApprovePosterAsync(int posterID)
    {
        // Find the poster in the database.
        var poster = await context.Poster
            .Include(p => p.Status)
            .FirstOrDefaultAsync(p => p.ID == posterID);

        // Check whether the poster exists.
        if (poster == null)
            throw new ResourceNotFoundException
            {
                ExceptionMessage = $"Poster with ID: {posterID} not found"
            };

        // Only Pending posters can be approved.
        if (poster.Status?.Status != "Pending Approval")
        {
            throw new InvalidOperationException(
                "Only pending posters can be approved."
            );
        }

        // Find the Visible status in the existing PosterStatus table.
        var visibleStatus = await context.PosterStatus
            .FirstOrDefaultAsync(ps => ps.Status == "Visible");

        // Make sure the Visible status exists.
        if (visibleStatus == null)
            throw new Exception("Visible poster status was not found.");

        // Update the poster's status to Visible.
        poster.StatusID = visibleStatus.ID;

        // Save the changes to the database.
        await context.SaveChangesAsync();

        // Return the updated poster.
        return GetPosterByID(posterID);
    }

    /// <summary>
    /// Rejects a pending poster by changing its status to Rejected.
    /// </summary>
    public async Task<PosterViewModel> RejectPosterAsync(int posterID)
    {
        // Find the poster in the database.
        var poster = await context.Poster
            .Include(p => p.Status)
            .FirstOrDefaultAsync(p => p.ID == posterID);

        // Check whether the poster exists.
        if (poster == null)
            throw new ResourceNotFoundException

            {
                ExceptionMessage = $"Poster with ID: {posterID} not found"
            };

        // Only Pending posters can be rejected.
        if (poster.Status?.Status != "Pending Approval")
        {
            throw new InvalidOperationException(
                "Only pending posters can be rejected."
            );
        };


        // Find the Rejected status in the existing PosterStatus table.
        var rejectedStatus = await context.PosterStatus
            .FirstOrDefaultAsync(ps => ps.Status == "Denied");

        // Make sure the Rejected status exists.
        if (rejectedStatus == null)
            throw new Exception("Denied poster status was not found.");

        // Update the poster's status to Rejected.
        poster.StatusID = rejectedStatus.ID;

        // Save the changes to the database.
        await context.SaveChangesAsync();

        // Return the updated poster.
        return GetPosterByID(posterID);
    }

    public IEnumerable<PosterViewModel> GetCurrentPostersByActivityCode(string activityCode)
    {
        return GetPosters()
            .Where(p => p.ExpirationDate > DateTime.Now 
            && p.Status == "Visible" 
            && p.VisibleDate < DateTime.Now 
            && p.ClubCode == activityCode)
            .OrderByDescending(p => p.Priority)
            .ThenBy(p => p.ExpirationDate);
    }

    // Currently will only get posters if someone is signed up for a club.
    // Can be modified to include all posters but prioritize personalized posters.
    //personalized posters
    public IEnumerable<PosterViewModel> GetPersonalizedPostersByUsername(string username)
    {
        var currentSessionCode = sessionService.GetCurrentSession().SessionCode;
        var currentMembershipCodes = membershipService.GetMemberships(username: username, sessionCode: currentSessionCode)
            .Select(m => m.ActivityCode);

        var res = GetCurrentPosters().Where(p => currentMembershipCodes.Contains(p.ClubCode));
   
        return res;
    }

    public IEnumerable<string> GetPosterStatuses()
    {
        return context.PosterStatus.Select(ps => ps.Status).AsEnumerable();
    }

    public IEnumerable<PosterViewModel> GetPostersByActivityCode(string activityCode)
    {
        return GetPosters().Where(p => p.ClubCode == activityCode);
    }

    public PosterViewModel GetPosterByID(int posterID)
    {
        return GetPosters().Where(p => p.ID == posterID).FirstOrDefault();
    }

    public async Task<PosterViewModel> PostPosterAsync(PosterUploadViewModel newPoster)
    {
        var poster = newPoster.ToPoster();

        // Set the poster status to Pending
        var pendingStatus = context.PosterStatus
            .FirstOrDefault(ps => ps.Status == "Pending Approval");

        if (pendingStatus == null)
            throw new Exception("Pending poster status was not found.This is weird.");

        poster.StatusID = pendingStatus.ID;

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

    private string GetImagePath(string filename)
    {
        var directoryPath = Path.Combine(webHostEnvironment.ContentRootPath, "browseable", "uploads", "posters", "images");

        if (!System.IO.Directory.Exists(directoryPath))
        {
            System.IO.Directory.CreateDirectory(directoryPath);
        }

        return Path.Combine(directoryPath, filename);
    }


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

    public async Task<PosterViewModel> HidePosterAsync(int posterID)
    {
        var poster = await context.Poster
            .Include(p => p.Status)  // <-- include Status here
            .FirstOrDefaultAsync(p => p.ID == posterID);

        if (poster == null)
            throw new ResourceNotFoundException { ExceptionMessage = $"Poster with ID: {posterID} not found" };

        poster.ExpirationDate = DateTime.Now;

        await context.SaveChangesAsync();

        return (PosterViewModel)poster;
    }




}
