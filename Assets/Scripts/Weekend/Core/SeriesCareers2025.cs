using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Draftmaster.Weekend
{
    // Real NASCAR careers to the end of the 2025 season, one row per driver PER SERIES: a Cup regular who
    // also runs Xfinity races has a Cup row and a National row, and the laptop's driver sheet shows the one for
    // the championship being browsed. Starts, wins, top 10s, poles and championship years.
    //
    // Covers every real driver in the Cup roster (CupRoster2026) and the National / Truck entry lists
    // (SeriesEntryLists2025). A series a driver never started a race in has no row.
    //
    // Source: each driver's Wikipedia infobox (Total_*_Races, *_Wins, *_Top_Tens, *_Poles, Best_*_Pos for
    // Cup, Busch = Xfinity, and Truck) as it stood on 31 December 2025, so the 2026 season is not in it.
    // Generated. Seeds the DriverSeriesStats table, which is where results get added from here on.
    public static class SeriesCareers2025
    {
        public readonly struct Record
        {
            public readonly int Starts, Wins, Top10s, Poles;
            public readonly int[] TitleYears;
            public int Titles => TitleYears.Length;

            public Record(int starts, int wins, int top10s, int poles, int[] titleYears)
            {
                Starts = starts; Wins = wins; Top10s = top10s; Poles = poles;
                TitleYears = titleYears ?? Array.Empty<int>();
            }
        }

        static readonly Dictionary<(string, RacingSeries), Record> Rows = new();
        static readonly List<(string name, RacingSeries series)> Order = new();

        static void R(string name, RacingSeries series, int starts, int wins, int top10s, int poles, params int[] titles)
        {
            Rows[(Key(name), series)] = new Record(starts, wins, top10s, poles, titles);
            Order.Add((name, series));
        }

        static SeriesCareers2025()
        {
            //  driver                   series                   starts wins top10 poles titles
            R("K. Larson",               RacingSeries.Cup,        402,  32, 204, 22, 2021, 2025);
            R("K. Larson",               RacingSeries.National,   120,  17,  86,  8);
            R("K. Larson",               RacingSeries.Trucks,      17,   4,  13,  2);
            R("C. Elliott",              RacingSeries.Cup,        356,  21, 190, 12, 2020);
            R("C. Elliott",              RacingSeries.National,    87,   6,  71,  3, 2014);
            R("C. Elliott",              RacingSeries.Trucks,      18,   3,  15,  3);
            R("W. Byron",                RacingSeries.Cup,        288,  16, 120, 16);
            R("W. Byron",                RacingSeries.National,    43,   5,  27,  3, 2017);
            R("W. Byron",                RacingSeries.Trucks,      31,   8,  20,  3);
            R("A. Bowman",               RacingSeries.Cup,        357,   8, 112,  7);
            R("A. Bowman",               RacingSeries.National,    57,   1,  19,  4);
            R("A. Bowman",               RacingSeries.Trucks,       4,   0,   1,  0);
            R("D. Hamlin",               RacingSeries.Cup,        718,  60, 376, 48);
            R("D. Hamlin",               RacingSeries.National,   164,  18, 101, 21);
            R("D. Hamlin",               RacingSeries.Trucks,      16,   2,  10,  1);
            R("C. Briscoe",              RacingSeries.Cup,        178,   5,  49,  9);
            R("C. Briscoe",              RacingSeries.National,    87,  11,  54,  2);
            R("C. Briscoe",              RacingSeries.Trucks,      29,   2,  18,  5);
            R("C. Bell",                 RacingSeries.Cup,        216,  13, 107, 14);
            R("C. Bell",                 RacingSeries.National,    81,  19,  51, 14);
            R("C. Bell",                 RacingSeries.Trucks,      58,   7,  44,  6, 2017);
            R("T. Gibbs",                RacingSeries.Cup,        114,   0,  33,  2);
            R("T. Gibbs",                RacingSeries.National,    66,  12,  41,  9, 2022);
            R("A. Cindric",              RacingSeries.Cup,        142,   3,  27,  1);
            R("A. Cindric",              RacingSeries.National,   133,  13,  89,  8, 2020);
            R("A. Cindric",              RacingSeries.Trucks,      29,   1,  16,  1);
            R("R. Blaney",               RacingSeries.Cup,        378,  17, 168, 12, 2023);
            R("R. Blaney",               RacingSeries.National,    70,   7,  57,  3);
            R("R. Blaney",               RacingSeries.Trucks,      58,   4,  40,  5);
            R("J. Logano",               RacingSeries.Cup,        609,  37, 300, 33, 2018, 2022, 2024);
            R("J. Logano",               RacingSeries.National,   179,  30, 145, 36);
            R("J. Logano",               RacingSeries.Trucks,       9,   2,   6,  2);
            R("R. Chastain",             RacingSeries.Cup,        259,   6,  70,  2);
            R("R. Chastain",             RacingSeries.National,   213,   2,  57,  1);
            R("R. Chastain",             RacingSeries.Trucks,     117,   5,  53,  4);
            R("S. van Gisbergen",        RacingSeries.Cup,         47,   6,  11,  4);
            R("S. van Gisbergen",        RacingSeries.National,    36,   4,  12,  5);
            R("S. van Gisbergen",        RacingSeries.Trucks,       1,   0,   0,  0);
            R("C. Zilisch",              RacingSeries.Cup,          3,   0,   0,  0);
            R("C. Zilisch",              RacingSeries.National,    34,  11,  25,  9);
            R("C. Zilisch",              RacingSeries.Trucks,       8,   0,   3,  2);
            R("J. Haley",                RacingSeries.Cup,        180,   1,  18,  0);
            R("J. Haley",                RacingSeries.National,   108,   4,  69,  0);
            R("J. Haley",                RacingSeries.Trucks,      53,   3,  33,  1);
            R("B. Wallace",              RacingSeries.Cup,        291,   3,  60,  3);
            R("B. Wallace",              RacingSeries.National,    88,   0,  36,  2);
            R("B. Wallace",              RacingSeries.Trucks,      51,   6,  30,  3);
            R("R. Herbst",               RacingSeries.Cup,         40,   0,   2,  0);
            R("R. Herbst",               RacingSeries.National,   179,   3,  88,  2);
            R("R. Herbst",               RacingSeries.Trucks,      11,   0,   4,  1);
            R("T. Reddick",              RacingSeries.Cup,        218,   8,  92, 11);
            R("T. Reddick",              RacingSeries.National,    99,  10,  58,  7, 2018, 2019);
            R("T. Reddick",              RacingSeries.Trucks,      63,   3,  40,  3);
            R("C. Heim",                 RacingSeries.Cup,          7,   0,   1,  0);
            R("C. Heim",                 RacingSeries.National,    20,   0,   6,  0);
            R("C. Heim",                 RacingSeries.Trucks,      89,  23,  68, 14, 2025);
            R("A. Dillon",               RacingSeries.Cup,        435,   6,  85,  6);
            R("A. Dillon",               RacingSeries.National,   156,   9, 107, 17, 2013);
            R("A. Dillon",               RacingSeries.Trucks,      73,   7,  48, 13, 2011);
            R("K. Busch",                RacingSeries.Cup,        750,  63, 392, 34, 2015, 2019);
            R("K. Busch",                RacingSeries.National,   367, 102, 267, 70, 2009);
            R("K. Busch",                RacingSeries.Trucks,     180,  67, 144, 23);
            R("A. Hill",                 RacingSeries.Cup,         15,   0,   1,  0);
            R("A. Hill",                 RacingSeries.National,   146,  14,  87,  6);
            R("A. Hill",                 RacingSeries.Trucks,     122,   8,  54,  3);
            R("B. Keselowski",           RacingSeries.Cup,        584,  36, 276, 18, 2012);
            R("B. Keselowski",           RacingSeries.National,   257,  39, 174, 22, 2010);
            R("B. Keselowski",           RacingSeries.Trucks,      66,   1,  15,  1);
            R("C. Buescher",             RacingSeries.Cup,        365,   6,  86,  1);
            R("C. Buescher",             RacingSeries.National,    74,   3,  36,  0, 2015);
            R("C. Buescher",             RacingSeries.Trucks,       1,   0,   0,  0);
            R("R. Preece",               RacingSeries.Cup,        214,   0,  30,  2);
            R("R. Preece",               RacingSeries.National,    62,   2,  21,  1);
            R("R. Preece",               RacingSeries.Trucks,      12,   2,  11,  1);
            R("D. Suárez",               RacingSeries.Cup,        323,   2,  75,  3);
            R("D. Suárez",               RacingSeries.National,    89,   4,  57,  6, 2016);
            R("D. Suárez",               RacingSeries.Trucks,      28,   1,  16,  1);
            R("M. McDowell",             RacingSeries.Cup,        537,   2,  50,  8);
            R("M. McDowell",             RacingSeries.National,    95,   1,  20,  2);
            R("M. McDowell",             RacingSeries.Trucks,       4,   0,   0,  0);
            R("C. Hocevar",              RacingSeries.Cup,         81,   0,  15,  1);
            R("C. Hocevar",              RacingSeries.National,     7,   0,   3,  0);
            R("C. Hocevar",              RacingSeries.Trucks,      81,   5,  34,  1);
            R("N. Gragson",              RacingSeries.Cup,        102,   0,  11,  0);
            R("N. Gragson",              RacingSeries.National,   139,  13,  99,  2);
            R("N. Gragson",              RacingSeries.Trucks,      47,   2,  30,  9);
            R("T. Gilliland",            RacingSeries.Cup,        144,   0,  15,  0);
            R("T. Gilliland",            RacingSeries.Trucks,      94,   3,  53,  2);
            R("L. Riggs",                RacingSeries.National,     3,   0,   1,  0);
            R("L. Riggs",                RacingSeries.Trucks,      54,   5,  28,  4);
            R("Z. Smith",                RacingSeries.Cup,         79,   0,  10,  1);
            R("Z. Smith",                RacingSeries.National,    12,   0,   8,  0);
            R("Z. Smith",                RacingSeries.Trucks,      97,   9,  61,  3, 2022);
            R("J. Nemechek",             RacingSeries.Cup,        104,   0,  15,  0);
            R("J. Nemechek",             RacingSeries.National,   111,  11,  67,  3);
            R("J. Nemechek",             RacingSeries.Trucks,     149,  13,  82,  9);
            R("E. Jones",                RacingSeries.Cup,        316,   3,  95,  2);
            R("E. Jones",                RacingSeries.National,    79,   9,  50, 15);
            R("E. Jones",                RacingSeries.Trucks,      42,   7,  35,  7, 2015);
            R("J. Johnson",              RacingSeries.Cup,        700,  83, 375, 36, 2006, 2007, 2008, 2009, 2010, 2013, 2016);
            R("J. Johnson",              RacingSeries.National,    93,   1,  24,  2);
            R("J. Johnson",              RacingSeries.Trucks,       1,   0,   0,  0);
            R("T. Dillon",               RacingSeries.Cup,        281,   0,   8,  0);
            R("T. Dillon",               RacingSeries.National,   165,   1,  92,  4);
            R("T. Dillon",               RacingSeries.Trucks,      76,   3,  38,  5);
            R("A. Allmendinger",         RacingSeries.Cup,        475,   3,  86,  5);
            R("A. Allmendinger",         RacingSeries.National,   131,  18,  86, 11);
            R("A. Allmendinger",         RacingSeries.Trucks,      14,   0,   3,  0);
            R("J. Berry",                RacingSeries.Cup,         84,   1,  15,  0);
            R("J. Berry",                RacingSeries.National,    97,   5,  52,  4);
            R("J. Berry",                RacingSeries.Trucks,      11,   0,   1,  0);
            R("C. Custer",               RacingSeries.Cup,        153,   1,  15,  1);
            R("C. Custer",               RacingSeries.National,   176,  15, 119, 21, 2023);
            R("C. Custer",               RacingSeries.Trucks,      42,   2,  24,  5);
            R("R. Stenhouse Jr.",        RacingSeries.Cup,        463,   4,  63,  3);
            R("R. Stenhouse Jr.",        RacingSeries.National,   110,   8,  63,  8, 2011, 2012);
            R("C. Ware",                 RacingSeries.Cup,        140,   0,   2,  0);
            R("C. Ware",                 RacingSeries.National,    28,   0,   1,  0);
            R("C. Ware",                 RacingSeries.Trucks,       7,   0,   0,  0);
            R("K. Grala",                RacingSeries.Cup,         31,   0,   2,  0);
            R("K. Grala",                RacingSeries.National,    81,   0,  20,  0);
            R("K. Grala",                RacingSeries.Trucks,      51,   1,  19,  1);
            R("J. Yeley",                RacingSeries.Cup,        396,   0,   9,  1);
            R("J. Yeley",                RacingSeries.National,   393,   0,  48,  3);
            R("J. Yeley",                RacingSeries.Trucks,      37,   0,   2,  0);
            R("J. Bilicki",              RacingSeries.Cup,        107,   0,   1,  0);
            R("J. Bilicki",              RacingSeries.National,   127,   0,   4,  0);
            R("J. Bilicki",              RacingSeries.Trucks,      13,   0,   2,  0);
            R("A. Alfredo",              RacingSeries.Cup,         43,   0,   2,  0);
            R("A. Alfredo",              RacingSeries.National,   151,   0,  23,  1);
            R("A. Alfredo",              RacingSeries.Trucks,      13,   0,   2,  0);
            R("C. Finchum",              RacingSeries.Cup,         12,   0,   0,  0);
            R("C. Finchum",              RacingSeries.National,   116,   0,   0,  0);
            R("K. Legge",                RacingSeries.Cup,          7,   0,   0,  0);
            R("K. Legge",                RacingSeries.National,    11,   0,   0,  0);
            R("J. Allgaier",             RacingSeries.Cup,         83,   0,   2,  0);
            R("J. Allgaier",             RacingSeries.National,   504,  28, 302, 12, 2024);
            R("J. Allgaier",             RacingSeries.Trucks,       8,   0,   0,  0);
            R("J. Love",                 RacingSeries.Cup,          5,   0,   0,  0);
            R("J. Love",                 RacingSeries.National,    66,   3,  40,  9, 2025);
            R("J. Love",                 RacingSeries.Trucks,       3,   0,   2,  0);
            R("H. Burton",               RacingSeries.Cup,        109,   1,   6,  0);
            R("H. Burton",               RacingSeries.National,   108,   4,  59,  1);
            R("H. Burton",               RacingSeries.Trucks,      40,   0,  18,  1);
            R("S. Mayer",                RacingSeries.National,   149,   8,  75,  3);
            R("S. Mayer",                RacingSeries.Trucks,      14,   1,   5,  0);
            R("A. Almirola",             RacingSeries.Cup,        460,   3,  96,  6);
            R("A. Almirola",             RacingSeries.National,   132,  10,  59,  5);
            R("A. Almirola",             RacingSeries.Trucks,      78,   2,  38,  0);
            R("S. Smith",                RacingSeries.National,   108,   3,  52,  3);
            R("S. Smith",                RacingSeries.Trucks,       9,   0,   6,  0);
            R("S. Creed",                RacingSeries.Cup,          1,   0,   0,  0);
            R("S. Creed",                RacingSeries.National,   136,   0,  68,  4);
            R("S. Creed",                RacingSeries.Trucks,      76,   8,  37,  1, 2020);
            R("B. Jones",                RacingSeries.National,   335,   7, 132, 14);
            R("B. Jones",                RacingSeries.Trucks,      56,   1,  27,  0);
            R("C. Eckes",                RacingSeries.National,    33,   0,  15,  0);
            R("C. Eckes",                RacingSeries.Trucks,     116,   9,  74,  9);
            R("C. Kvapil",               RacingSeries.National,    42,   0,  18,  0);
            R("C. Kvapil",               RacingSeries.Trucks,       2,   0,   0,  0);
            R("T. Gray",                 RacingSeries.National,    45,   1,  17,  3);
            R("N. Sanchez",              RacingSeries.National,    41,   1,  13,  0);
            R("N. Sanchez",              RacingSeries.Trucks,      47,   2,  26,  7);
            R("W. Sawalich",             RacingSeries.National,    34,   0,   9,  2);
            R("W. Sawalich",             RacingSeries.Trucks,      21,   0,   4,  1);
            R("J. Burton",               RacingSeries.Cup,         34,   0,   0,  0);
            R("J. Burton",               RacingSeries.National,   208,   2,  48,  0);
            R("J. Burton",               RacingSeries.Trucks,      57,   1,  21,  7);
            R("B. Poole",                RacingSeries.Cup,         43,   0,   1,  0);
            R("B. Poole",                RacingSeries.National,   190,   0,  44,  1);
            R("B. Poole",                RacingSeries.Trucks,      38,   0,   4,  0);
            R("D. Thompson",             RacingSeries.National,    35,   0,   8,  0);
            R("D. Thompson",             RacingSeries.Trucks,      70,   0,  11,  0);
            R("D. Dye",                  RacingSeries.National,    45,   0,  10,  0);
            R("D. Dye",                  RacingSeries.Trucks,      46,   0,  10,  1);
            R("R. Sieg",                 RacingSeries.Cup,          6,   0,   0,  0);
            R("R. Sieg",                 RacingSeries.National,   400,   0,  75,  0);
            R("R. Sieg",                 RacingSeries.Trucks,     108,   0,   7,  0);
            R("P. Retzlaff",             RacingSeries.Cup,          2,   0,   1,  0);
            R("P. Retzlaff",             RacingSeries.National,   107,   0,  15,  2);
            R("P. Retzlaff",             RacingSeries.Trucks,       1,   0,   0,  0);
            R("J. Clements",             RacingSeries.National,   530,   2,  42,  0);
            R("L. Honeyman",             RacingSeries.National,    56,   0,   4,  0);
            R("L. Honeyman",             RacingSeries.Trucks,       1,   0,   0,  0);
            R("J. Williams",             RacingSeries.Cup,          5,   0,   0,  0);
            R("J. Williams",             RacingSeries.National,   249,   0,  17,  0);
            R("J. Williams",             RacingSeries.Trucks,       2,   0,   0,  0);
            R("M. Massey",               RacingSeries.National,    68,   0,   3,  0);
            R("M. Massey",               RacingSeries.Trucks,      31,   0,   0,  0);
            R("B. Perkins",              RacingSeries.National,   108,   0,   5,  0);
            R("B. Perkins",              RacingSeries.Trucks,      22,   0,   0,  0);
            R("M. DiBenedetto",          RacingSeries.Cup,        248,   0,  31,  0);
            R("M. DiBenedetto",          RacingSeries.National,   127,   0,   6,  0);
            R("M. DiBenedetto",          RacingSeries.Trucks,      43,   1,  19,  0);
            R("G. Van Alst",             RacingSeries.National,    15,   0,   0,  0);
            R("G. Van Alst",             RacingSeries.Trucks,       9,   0,   0,  0);
            R("K. Sieg",                 RacingSeries.National,   114,   0,   4,  0);
            R("G. Smithley",             RacingSeries.Cup,         76,   0,   0,  0);
            R("G. Smithley",             RacingSeries.National,   205,   0,   6,  0);
            R("G. Smithley",             RacingSeries.Trucks,      10,   0,   0,  0);
            R("J. Gase",                 RacingSeries.Cup,         93,   0,   0,  0);
            R("J. Gase",                 RacingSeries.National,   304,   0,   4,  0);
            R("J. Gase",                 RacingSeries.Trucks,       6,   0,   0,  0);
            R("R. Ellis",                RacingSeries.Cup,          6,   0,   0,  0);
            R("R. Ellis",                RacingSeries.National,   164,   0,   1,  0);
            R("R. Ellis",                RacingSeries.Trucks,      26,   0,   0,  0);
            R("C. Smith",                RacingSeries.Cup,          3,   0,   0,  0);
            R("C. Smith",                RacingSeries.National,    69,   3,  36,  6);
            R("C. Smith",                RacingSeries.Trucks,      87,   7,  51,  1);
            R("G. Enfinger",             RacingSeries.Cup,          1,   0,   0,  0);
            R("G. Enfinger",             RacingSeries.National,     1,   0,   0,  0);
            R("G. Enfinger",             RacingSeries.Trucks,     221,  12, 129,  6);
            R("T. Majeski",              RacingSeries.National,    15,   0,   3,  0);
            R("T. Majeski",              RacingSeries.Trucks,     114,   6,  66, 11, 2024);
            R("M. Crafton",              RacingSeries.Cup,          3,   0,   0,  0);
            R("M. Crafton",              RacingSeries.National,     4,   0,   3,  0);
            R("M. Crafton",              RacingSeries.Trucks,     592,  15, 333, 16, 2013, 2014, 2019);
            R("D. Hemric",               RacingSeries.Cup,         83,   0,   7,  1);
            R("D. Hemric",               RacingSeries.National,   189,   1, 105,  6, 2021);
            R("D. Hemric",               RacingSeries.Trucks,      75,   1,  45,  0);
            R("B. Rhodes",               RacingSeries.Cup,          1,   0,   0,  0);
            R("B. Rhodes",               RacingSeries.National,    10,   0,   2,  0);
            R("B. Rhodes",               RacingSeries.Trucks,     235,   7, 120,  6, 2021, 2023);
            R("S. Friesen",              RacingSeries.Cup,          1,   0,   0,  0);
            R("S. Friesen",              RacingSeries.Trucks,     200,   4,  91,  4);
            R("G. Ruggiero",             RacingSeries.Trucks,      25,   1,  11,  2);
            R("R. Caruth",               RacingSeries.National,    22,   0,   0,  0);
            R("R. Caruth",               RacingSeries.Trucks,      75,   2,  29,  2);
            R("T. Ankrum",               RacingSeries.Trucks,     161,   2,  65,  1);
            R("K. Honeycutt",            RacingSeries.National,     2,   0,   0,  0);
            R("K. Honeycutt",            RacingSeries.Trucks,      59,   0,  24,  0);
            R("J. Garcia",               RacingSeries.Trucks,      75,   0,  21,  3);
            R("B. Crews",                RacingSeries.Trucks,      10,   0,   3,  0);
            R("T. Gray",                 RacingSeries.Trucks,     142,   0,  33,  2);
            R("C. Day",                  RacingSeries.National,    11,   0,   2,  0);
            R("C. Day",                  RacingSeries.Trucks,      13,   0,   3,  1);
            R("C. Mosack",               RacingSeries.National,    34,   0,   4,  0);
            R("C. Mosack",               RacingSeries.Trucks,      36,   0,   8,  1);
            R("A. Pérez de Lara",        RacingSeries.National,     1,   0,   0,  0);
            R("A. Pérez de Lara",        RacingSeries.Trucks,      27,   0,   4,  0);
            R("B. Currey",               RacingSeries.Cup,         12,   0,   0,  0);
            R("B. Currey",               RacingSeries.National,   111,   0,   2,  0);
            R("B. Currey",               RacingSeries.Trucks,      83,   0,  10,  0);
            R("D. Sutton",               RacingSeries.Trucks,      32,   0,   3,  0);
            R("M. Mills",                RacingSeries.Cup,          1,   0,   0,  0);
            R("M. Mills",                RacingSeries.National,   124,   0,   1,  0);
            R("M. Mills",                RacingSeries.Trucks,      71,   0,   5,  0);
            R("F. Muniz",                RacingSeries.National,     2,   0,   0,  0);
            R("F. Muniz",                RacingSeries.Trucks,      25,   0,   1,  0);
            R("S. Boyd",                 RacingSeries.Cup,          3,   0,   0,  0);
            R("S. Boyd",                 RacingSeries.National,    50,   0,   0,  0);
            R("S. Boyd",                 RacingSeries.Trucks,     156,   1,   5,  0);
            R("N. Byrd",                 RacingSeries.National,     3,   0,   0,  0);
            R("N. Byrd",                 RacingSeries.Trucks,      18,   0,   0,  0);
            R("T. Breidinger",           RacingSeries.Trucks,      29,   0,   0,  0);
            R("J. Reaume",               RacingSeries.National,    35,   0,   0,  0);
            R("J. Reaume",               RacingSeries.Trucks,      83,   0,   1,  0);
        }

        // A driver's career in one series, or false when they never started a race in it (or are not a real
        // driver on file — the player's own driver is deliberately not here).
        public static bool TryGet(string driverName, RacingSeries series, out Record record) =>
            Rows.TryGetValue((Key(driverName), series), out record);

        // Every row, in file order: what the DriverSeriesStats table is seeded from.
        public static IEnumerable<(string name, RacingSeries series, Record record)> All()
        {
            foreach (var (name, series) in Order) yield return (name, series, Rows[(Key(name), series)]);
        }

        // How a name is matched: lower case, letters only, accents dropped — so "D. Suarez" finds
        // "D. Suárez" and "J Yeley" finds "J. Yeley".
        public static string Key(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            var sb = new StringBuilder(name.Length);
            foreach (char c in name.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetter(c)) sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }
    }
}
