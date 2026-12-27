using InPlay.Models.Entities;
using InPlay.Services;
using InPlay.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InPlay.Controllers;

[Authorize(Policy = "StudentOnly")]
public class FacilitiesController : BaseController
{
    private readonly ReservationService _reservations;

    public FacilitiesController(ReservationService reservations) => _reservations = reservations;

    private List<(FacilityReservation r, string facility)> MyUpcoming() =>
        _reservations.GetUserReservations(CurrentUserId)
            .Where(r => r.ReservationStatus == ReservationStatus.Confirmed && r.StartsAt > DateTime.Now)
            .Select(r => (r, _reservations.GetFacility(r.FacilityId)?.FacilityName ?? "Facility")).ToList();

    // ---------------- 08 · Book a facility (+ 08d shared capacity, 08e confirmed toast)
    [HttpGet]
    public IActionResult Index(int? facilityId, DateOnly? week, DateOnly? date, TimeOnly? time)
    {
        var facilities = _reservations.GetSportsFacilities();
        if (facilities.Count == 0) return View("NoFacilities");
        var facility = facilities.FirstOrDefault(f => f.FacilityId == facilityId) ?? facilities[0];
        var weekStart = ReservationService.WeekStartOf(week ?? date ?? DateOnly.FromDateTime(DateTime.Today));
        var grid = _reservations.GetFacilityAvailability(facility.FacilityId, weekStart, CurrentUserId);

        SlotCell? selected = null;
        if (date != null && time != null && grid.Cells.TryGetValue((date.Value, time.Value), out var cell)) selected = cell;

        var upcoming = MyUpcoming();
        return View(new FacilitiesPage
        {
            Facilities = facilities,
            Grid = grid,
            Selected = selected,
            Upcoming = upcoming,
            MyUpcomingCount = upcoming.Count,
            SelectedBookedCount = selected != null && facility.IsShared ? _reservations.CountInSlot(facility.FacilityId, selected.Date, selected.Start) : null
        });
    }

    [HttpPost]
    public IActionResult Reserve(int facilityId, DateOnly date, TimeOnly start)
    {
        var result = _reservations.CreateReservation(CurrentUserId, facilityId, date, start);
        Toast(result, "Reservation confirmed", "Reservation failed");
        return RedirectToAction(nameof(Index), new { facilityId, week = ReservationService.WeekStartOf(date).ToString("yyyy-MM-dd") });
    }

    // "My reservations" page removed – old links (notifications) go to the booking page
    [HttpGet]
    public IActionResult MyReservations() => RedirectToAction(nameof(Index));

    [HttpPost]
    public IActionResult Cancel(int id, string? returnUrl)
    {
        Toast(_reservations.CancelReservation(CurrentUserId, id), "Reservation cancelled");
        return BackTo(returnUrl, nameof(Index), "Facilities");
    }
}
