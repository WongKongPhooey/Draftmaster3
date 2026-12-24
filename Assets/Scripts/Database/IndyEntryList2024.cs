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
        new SeriesEntryLists2025.Entry(10, "Álex",      "Palou",       "Chip Ganassi Racing",            "HON", 1997),
        new SeriesEntryLists2025.Entry(26, "Colton",    "Herta",       "Andretti Global",                "HON", 2000),
        new SeriesEntryLists2025.Entry(3,  "Scott",     "McLaughlin",  "Team Penske",                    "CHV", 1993),
        new SeriesEntryLists2025.Entry(12, "Will",      "Power",       "Team Penske",                    "CHV", 1981),
        new SeriesEntryLists2025.Entry(5,  "Pato",      "O'Ward",      "Arrow McLaren",                  "CHV", 1999),
        new SeriesEntryLists2025.Entry(9,  "Scott",     "Dixon",       "Chip Ganassi Racing",            "HON", 1980),
        new SeriesEntryLists2025.Entry(27, "Kyle",      "Kirkwood",    "Andretti Global",                "HON", 1998),
        new SeriesEntryLists2025.Entry(2,  "Josef",     "Newgarden",   "Team Penske",                    "CHV", 1990),
        new SeriesEntryLists2025.Entry(14, "Santino",   "Ferrucci",    "A. J. Foyt Enterprises",         "CHV", 1998),
        new SeriesEntryLists2025.Entry(7,  "Alexander", "Rossi",       "Arrow McLaren",                  "CHV", 1991),
        new SeriesEntryLists2025.Entry(45, "Christian", "Lundgaard",   "Rahal Letterman Lanigan Racing", "HON", 2001),
        new SeriesEntryLists2025.Entry(60, "Felix",     "Rosenqvist",  "Meyer Shank Racing",             "HON", 1991),
        new SeriesEntryLists2025.Entry(21, "Rinus",     "VeeKay",      "Ed Carpenter Racing",            "CHV", 2000),
        new SeriesEntryLists2025.Entry(11, "Marcus",    "Armstrong",   "Chip Ganassi Racing",            "HON", 2000),
        new SeriesEntryLists2025.Entry(28, "Marcus",    "Ericsson",    "Andretti Global",                "HON", 1990),
        new SeriesEntryLists2025.Entry(8,  "Linus",     "Lundqvist",   "Chip Ganassi Racing",            "HON", 1999),
        new SeriesEntryLists2025.Entry(77, "Romain",    "Grosjean",    "Juncos Hollinger Racing",        "CHV", 1986),
        new SeriesEntryLists2025.Entry(15, "Graham",    "Rahal",       "Rahal Letterman Lanigan Racing", "HON", 1989),
        new SeriesEntryLists2025.Entry(75, "Takuma",    "Sato",        "Rahal Letterman Lanigan Racing", "HON", 1977),
        new SeriesEntryLists2025.Entry(16, "Hélio",     "Castroneves", "Meyer Shank Racing",             "HON", 1975),
        new SeriesEntryLists2025.Entry(17, "Kyle",      "Larson",      "Arrow McLaren",                  "CHV", 1992),
        new SeriesEntryLists2025.Entry(30, "Pietro",    "Fittipaldi",  "Rahal Letterman Lanigan Racing", "HON", 1996),
        new SeriesEntryLists2025.Entry(41, "Sting Ray", "Robb",        "A. J. Foyt Enterprises",         "CHV", 2001),
        new SeriesEntryLists2025.Entry(4,  "Kyffin",    "Simpson",     "Chip Ganassi Racing",            "HON", 2004),
        new SeriesEntryLists2025.Entry(20, "Christian", "Rasmussen",   "Ed Carpenter Racing",            "CHV", 2000),
        new SeriesEntryLists2025.Entry(6,  "Nolan",     "Siegel",      "Arrow McLaren",                  "CHV", 2004),
        new SeriesEntryLists2025.Entry(18, "Jack",      "Harvey",      "Dale Coyne Racing",              "HON", 1993),
        new SeriesEntryLists2025.Entry(24, "Conor",     "Daly",        "Dreyer & Reinbold Racing",       "CHV", 1991),
        new SeriesEntryLists2025.Entry(23, "Ryan",      "Hunter-Reay", "Dreyer & Reinbold Racing",       "CHV", 1980),
        new SeriesEntryLists2025.Entry(78, "Agustín",   "Canapino",    "Juncos Hollinger Racing",        "CHV", 1990),
        new SeriesEntryLists2025.Entry(33, "Ed",        "Carpenter",   "Ed Carpenter Racing",            "CHV", 1981),
        new SeriesEntryLists2025.Entry(98, "Marco",     "Andretti",    "Andretti Global",                "HON", 1987),
        new SeriesEntryLists2025.Entry(66, "Tom",       "Blomqvist",   "Meyer Shank Racing",             "HON", 1993),
        new SeriesEntryLists2025.Entry(51, "Luca",      "Ghiotto",     "Dale Coyne Racing",              "HON", 1995),
    };
}
