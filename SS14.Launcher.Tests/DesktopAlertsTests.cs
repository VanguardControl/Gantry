// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using NUnit.Framework;
using SS14.Launcher.Models.Alerts;
using SS14.Launcher.Models.Data;

namespace SS14.Launcher.Tests;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class DesktopAlertsTests
{
    [Test]
    public void AllOfThemAreOffAtFirst()
    {
        Assert.That(CVars.AlertNewShift.DefaultValue, Is.False);
        Assert.That(CVars.AlertServerBack.DefaultValue, Is.False);
        Assert.That(CVars.AlertUpdate.DefaultValue, Is.False);
    }

    [TestCase("Wolfgate", "Wolfgate")]
    [TestCase("  Two\nlines\u0007 ", "Two lines")]
    [TestCase("Longer than ten", "Longer th…")]
    [TestCase("12345678\U0001F680 rocket", "12345678…")]
    public void ANameBecomesOneShortLine(string name, string expected)
    {
        Assert.That(DesktopAlerts.Clean(name, 10), Is.EqualTo(expected));
    }

    [Test]
    public void AServerNameIsNeverAnOptionOrMarkup()
    {
        if (!OperatingSystem.IsLinux())
            Assert.Ignore("Only for Linux");

        var arguments = LinuxAlerts.MakeArguments("--icon=/etc/passwd", "<a href=\"x\">R&D</a>");
        Assert.That(arguments[^3..], Is.EqualTo(new[] { "--", "--icon=/etc/passwd", "&lt;a href=\"x\"&gt;R&amp;D&lt;/a&gt;" }));
        Assert.That(arguments, Does.Contain("--hint=boolean:suppress-sound:true"));
    }
}
