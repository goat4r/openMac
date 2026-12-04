// Installed-apps support (ARPHELPLINK), about (ARPURLINFOABOUT) and update (ARPURLUPDATEINFO) links are Package
// properties built from OpenMacGitHubRepository: https://github.com/{repo}, https://github.com/{repo} and
// https://github.com/{repo}/releases.

function ShowOpenMacRemovalNotice() {
    var record = Session.Installer.CreateRecord(0);
    record.StringData(0) = Session.Property("OpenMacRemovalNotice");
    // An installer message keeps the modeless Welcome visible while the warning owns focus.
    var warning = 0x02000000 | 0x30;
    if (Session.Message(warning, record) === 1) {
        Session.Property("OpenMacNoticeSeen") = "1";
    }
    return 1;
}

function DescribeRemainingOpenMacFolder() {
    var folder = Session.Property("INSTALLFOLDER");
    var finished = Session.Property("OpenMacCompletionText");
    if (!/^[A-Za-z]:\\/.test(folder) || !finished) return 1;
    var files = new ActiveXObject("Scripting.FileSystemObject");
    var drive = files.GetDrive(files.GetDriveName(folder));
    if ((drive.DriveType === 1 || drive.DriveType === 2) && files.FolderExists(folder)) {
        Session.Property("OpenMacCompletionText") = finished + "\r\n\r\nThe installation folder remains on your computer.\r\n" + folder;
    }
    return 1;
}
