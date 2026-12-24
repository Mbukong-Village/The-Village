namespace Api.Data;

// Version 1 of the house rules (everyone, before their first post or comment) and of the Mentor code
// of conduct (Mentor applications). A first draft for the content team to check. The web stub
// (packages/client/src/api/stubPostApi.ts STUB_HOUSE_RULES) has the same house rules. Later wording is
// published as a new version, which everyone accepts again; change these only with a migration.
public static class RulesSeed
{
    public const string HouseRules =
        """
        The Village house rules

        1. Be kind. Disagree with ideas, never with people. No bullying, shaming or name-calling.
        2. Keep children safe and private. Don't share a child's full name, school, address, photos or anything else that could identify them, whether they're yours or someone else's.
        3. Keep it about parenting and family life. No selling, advertising or spam.
        4. Share experience, not diagnoses. Tips from other parents don't replace advice from a doctor, health visitor or other professional. In an emergency, call your local emergency number.
        5. Respect privacy. What people share here stays here: don't screenshot it or post it elsewhere.
        6. Report, don't retaliate. If something doesn't feel right, use Report and our moderators will look at it.

        Breaking these rules can mean your posts are removed or your account is suspended.
        """;

    public const string MentorCodeOfConduct =
        """
        The Village Mentor code of conduct

        1. Listen first. Help parents find their own way rather than telling them what they must do.
        2. Stay within your experience. Share what you've lived and learned, and point parents to a doctor, health visitor or other professional for medical, legal or mental health questions.
        3. Keep what parents share private. Never repeat it or post it elsewhere.
        4. Keep contact in The Village. Don't move conversations to personal phone numbers, email or social media, and never ask for or accept money or gifts.
        5. Never meet or contact a child alone, online or in person.
        6. Raise concerns at once. If you think a child or parent may be at risk of harm, report it through The Village straight away, and call emergency services if someone is in immediate danger.
        7. Treat every family fairly and with respect, whatever their background, beliefs or way of parenting.

        Breaking this code can mean losing your Mentor role.
        """;
}
