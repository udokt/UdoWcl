using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace UdoWcl.Models.Migrations
{
    /// <inheritdoc />
    public partial class AddLegalDocuments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "legaldocuments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Slug = table.Column<string>(type: "text", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    HtmlContent = table.Column<string>(type: "text", nullable: false),
                    Version = table.Column<string>(type: "text", nullable: false),
                    UpdatedByUserId = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_legaldocuments", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_legaldocuments_Slug",
                table: "legaldocuments",
                column: "Slug",
                unique: true);

            // Seed initial Terms document
            migrationBuilder.InsertData(
                table: "legaldocuments",
                columns: ["Id", "Slug", "Title", "HtmlContent", "Version", "UpdatedByUserId", "CreatedAt", "UpdatedAt"],
                values: new object[]
                {
                    1,
                    "terms",
                    "Όροι Χρήσης & Πολιτική Απορρήτου",
                    """
                    <h2>1. Αποδοχή Όρων</h2>
                    <p>Με τη χρήση της εφαρμογής udo ή του παρόντος ιστότοπου, αποδέχεστε πλήρως και ανεπιφύλακτα τους παρόντες Όρους Χρήσης. Εάν δεν συμφωνείτε, παρακαλούμε να σταματήσετε αμέσως τη χρήση της υπηρεσίας.</p>
                    <p>Η εταιρεία διατηρεί το δικαίωμα να τροποποιεί τους παρόντες όρους οποτεδήποτε. Η συνέχεια χρήσης συνιστά αποδοχή των νέων όρων.</p>

                    <h2>2. Περιγραφή Υπηρεσίας</h2>
                    <p>Το udo είναι ένα ψηφιακό πρόγραμμα επιβράβευσης πιστών πελατών που επιτρέπει στα μέλη να:</p>
                    <ul>
                        <li>Συλλέγουν πόντους μέσω σαρωματός αποδείξεων (QR code)</li>
                        <li>Εξαργυρώνουν πόντους για δώρα, εκπτώσεις και κουπόνια</li>
                        <li>Αναβαθμίζονται σε ανώτερα επίπεδα μέλους</li>
                        <li>Λαμβάνουν εξατομικευμένες προσφορές</li>
                    </ul>
                    <p>Η υπηρεσία παρέχεται «ως έχει» και η εταιρεία δεν εγγυάται αδιάλειπτη ή αλάνθαστη λειτουργία.</p>

                    <h2>3. Εγγραφή &amp; Λογαριασμός</h2>
                    <p>Για να χρησιμοποιήσετε το udo απαιτείται:</p>
                    <ul>
                        <li>Ελληνικός αριθμός κινητού τηλεφώνου (69XXXXXXXX)</li>
                        <li>Ηλικία άνω των 16 ετών</li>
                        <li>Επαλήθευση μέσω SMS (One-Time Password)</li>
                    </ul>
                    <p>Είστε αποκλειστικά υπεύθυνοι για τη διατήρηση της ασφάλειας του λογαριασμού σας.</p>

                    <h2>4. Συλλογή &amp; Επεξεργασία Δεδομένων (GDPR)</h2>
                    <p><strong>Υπεύθυνος Επεξεργασίας:</strong> Η εταιρεία udo.</p>
                    <p><strong>Δεδομένα που συλλέγουμε:</strong></p>
                    <ul>
                        <li>Αριθμός κινητού τηλεφώνου (για ταυτοποίηση)</li>
                        <li>Ονοματεπώνυμο (προαιρετικό, για εξατομίκευση)</li>
                        <li>Ιστορικό αποδείξεων και συναλλαγών πόντων</li>
                        <li>Δεδομένα χρήσης εφαρμογής (για βελτίωση υπηρεσιών)</li>
                    </ul>
                    <p><strong>Νομική βάση:</strong> Εκτέλεση σύμβασης (αρ. 6 παρ. 1β GDPR) και έννομο συμφέρον (αρ. 6 παρ. 1στ GDPR).</p>
                    <p><strong>Διατήρηση δεδομένων:</strong> Διατηρούνται ενόσω ο λογαριασμός είναι ενεργός και διαγράφονται εντός 30 ημερών από αίτημα διαγραφής.</p>

                    <h2>5. Δικαιώματα Υποκειμένου Δεδομένων</h2>
                    <p>Βάσει GDPR έχετε δικαίωμα πρόσβασης, διόρθωσης, διαγραφής, φορητότητας και εναντίωσης.</p>
                    <p>Επικοινωνήστε: <strong>privacy@udo.gr</strong></p>
                    <p>Μπορείτε επίσης να υποβάλετε καταγγελία στην ΑΠΔΠΧ (www.dpa.gr).</p>

                    <h2>6. Cookies</h2>
                    <p>Χρησιμοποιούμε αποκλειστικά απαραίτητα cookies για τη λειτουργία της υπηρεσίας. Δεν χρησιμοποιούμε cookies διαφήμισης ή παρακολούθησης τρίτων.</p>

                    <h2>7. Πόντοι &amp; Εξαργύρωση</h2>
                    <p>Οι πόντοι δεν έχουν χρηματική αξία και δεν μπορούν να μεταφερθούν ή ανταλλαγούν με μετρητά. Η εταιρεία διατηρεί το δικαίωμα τροποποίησης των κανόνων εξαργύρωσης.</p>

                    <h2>8. Περιορισμός Ευθύνης</h2>
                    <p>Η εταιρεία δεν ευθύνεται για απώλεια πόντων λόγω τεχνικής βλάβης, αδυναμία σύνδεσης ή μη εξουσιοδοτημένη πρόσβαση στον λογαριασμό σας.</p>

                    <h2>9. Εφαρμοστέο Δίκαιο</h2>
                    <p>Οι παρόντες Όροι διέπονται από το Ελληνικό Δίκαιο και την Ευρωπαϊκή νομοθεσία. Αρμόδια δικαστήρια: Αθήνα.</p>
                    """,
                    "Ιανουάριος 2025",
                    null,
                    new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                    new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "legaldocuments");
        }
    }
}
