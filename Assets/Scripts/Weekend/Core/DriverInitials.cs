namespace Draftmaster.Weekend
{
    // Drivers go by an initial and a surname everywhere in the game: "K. Larson", never the first name. The
    // rosters are written that way; this is the rule itself, for names that come from somewhere older (a save
    // made before it).
    public static class DriverInitials
    {
        // "Kyle" -> "K.", "J.J." -> "J.". An initial is left as it is, and nothing stays nothing.
        public static string Of(string firstName)
        {
            if (string.IsNullOrWhiteSpace(firstName)) return "";
            return firstName.Trim()[0] + ".";
        }

        // The whole name, split at its first space: "Kyle Larson" -> "K. Larson". One word is left alone.
        public static string Shorten(string fullName)
        {
            if (string.IsNullOrWhiteSpace(fullName)) return "";
            string name = fullName.Trim();
            int space = name.IndexOf(' ');
            return space < 0 ? name : Of(name) + " " + name.Substring(space + 1).TrimStart();
        }
    }
}
