using System.Collections.Generic;
using Draftmaster.Weekend;

// The Indy Open Wheel field: the drivers and numbers the irl24 paint in Resources was drawn for (DriverNames.irl24),
// with their full names, teams and engines for 2024. Every number here has an irl24livery<number>.
//
// Order is talent order, because SimulatedField rates down the list: the 2024 points standings, with the drivers
// who only ran a few races placed among them by reputation. #55 has paint but no driver, so it is not entered. #16 is
// Castroneves' number in the paint; he really ran #06.
public static class IndyEntryList2024
{
    // The Series row (DummySeries) this field belongs to, and the paint it races in.
    public const string SeriesCode = "IOW";
    public const string Carset = "irl24";

    public static readonly IReadOnlyList<SeriesEntryLists2025.Entry> Entries = new[]
    {
        //                              num first        last           team                              engine born
        new SeriesEntryLists2025.Entry(10, "Á.",        "Palou",       "Chip Ganassi Racing",            "HON", 1997),
        new SeriesEntryLists2025.Entry(26, "C.",        "Herta",       "Andretti Global",                "HON", 2000),
        new SeriesEntryLists2025.Entry(3,  "S.",        "McLaughlin",  "Team Penske",                    "CHV", 1993),
        new SeriesEntryLists2025.Entry(12, "W.",        "Power",       "Team Penske",                    "CHV", 1981),
        new SeriesEntryLists2025.Entry(5,  "P.",        "O'Ward",      "Arrow McLaren",                  "CHV", 1999),
        new SeriesEntryLists2025.Entry(9,  "S.",        "Dixon",       "Chip Ganassi Racing",            "HON", 1980),
        new SeriesEntryLists2025.Entry(27, "K.",        "Kirkwood",    "Andretti Global",                "HON", 1998),
        new SeriesEntryLists2025.Entry(2,  "J.",        "Newgarden",   "Team Penske",                    "CHV", 1990),
        new SeriesEntryLists2025.Entry(14, "S.",        "Ferrucci",    "A. J. Foyt Enterprises",         "CHV", 1998),
        new SeriesEntryLists2025.Entry(7,  "A.",        "Rossi",       "Arrow McLaren",                  "CHV", 1991),
        new SeriesEntryLists2025.Entry(45, "C.",        "Lundgaard",   "Rahal Letterman Lanigan Racing", "HON", 2001),
        new SeriesEntryLists2025.Entry(60, "F.",        "Rosenqvist",  "Meyer Shank Racing",             "HON", 1991),
        new SeriesEntryLists2025.Entry(21, "R.",        "VeeKay",      "Ed Carpenter Racing",            "CHV", 2000),
        new SeriesEntryLists2025.Entry(11, "M.",        "Armstrong",   "Chip Ganassi Racing",            "HON", 2000),
        new SeriesEntryLists2025.Entry(28, "M.",        "Ericsson",    "Andretti Global",                "HON", 1990),
        new SeriesEntryLists2025.Entry(8,  "L.",        "Lundqvist",   "Chip Ganassi Racing",            "HON", 1999),
        new SeriesEntryLists2025.Entry(77, "R.",        "Grosjean",    "Juncos Hollinger Racing",        "CHV", 1986),
        new SeriesEntryLists2025.Entry(15, "G.",        "Rahal",       "Rahal Letterman Lanigan Racing", "HON", 1989),
        new SeriesEntryLists2025.Entry(75, "T.",        "Sato",        "Rahal Letterman Lanigan Racing", "HON", 1977),
        new SeriesEntryLists2025.Entry(16, "H.",        "Castroneves", "Meyer Shank Racing",             "HON", 1975),
        new SeriesEntryLists2025.Entry(17, "K.",        "Larson",      "Arrow McLaren",                  "CHV", 1992),
        new SeriesEntryLists2025.Entry(30, "P.",        "Fittipaldi",  "Rahal Letterman Lanigan Racing", "HON", 1996),
        new SeriesEntryLists2025.Entry(41, "S.",        "Robb",        "A. J. Foyt Enterprises",         "CHV", 2001),
        new SeriesEntryLists2025.Entry(4,  "K.",        "Simpson",     "Chip Ganassi Racing",            "HON", 2004),
        new SeriesEntryLists2025.Entry(20, "C.",        "Rasmussen",   "Ed Carpenter Racing",            "CHV", 2000),
        new SeriesEntryLists2025.Entry(6,  "N.",        "Siegel",      "Arrow McLaren",                  "CHV", 2004),
        new SeriesEntryLists2025.Entry(18, "J.",        "Harvey",      "Dale Coyne Racing",              "HON", 1993),
        new SeriesEntryLists2025.Entry(24, "C.",        "Daly",        "Dreyer & Reinbold Racing",       "CHV", 1991),
        new SeriesEntryLists2025.Entry(23, "R.",        "Hunter-Reay", "Dreyer & Reinbold Racing",       "CHV", 1980),
        new SeriesEntryLists2025.Entry(78, "A.",        "Canapino",    "Juncos Hollinger Racing",        "CHV", 1990),
        new SeriesEntryLists2025.Entry(33, "E.",        "Carpenter",   "Ed Carpenter Racing",            "CHV", 1981),
        new SeriesEntryLists2025.Entry(98, "M.",        "Andretti",    "Andretti Global",                "HON", 1987),
        new SeriesEntryLists2025.Entry(66, "T.",        "Blomqvist",   "Meyer Shank Racing",             "HON", 1993),
        new SeriesEntryLists2025.Entry(51, "L.",        "Ghiotto",     "Dale Coyne Racing",              "HON", 1995),
    };
}
