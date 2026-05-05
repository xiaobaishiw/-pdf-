namespace InkboardPdfStudio.Services.Documents;

public interface IPageOperationService
{
    void InsertBlankPage(string pdfPath, int afterPage, double width, double height);
    void InsertLinedPage(string pdfPath, int afterPage, double width, double height, double lineSpacing);
    void InsertPageFromImage(string pdfPath, int afterPage, string imagePath);
    void DeletePage(string pdfPath, int pageNumber);
    void MovePage(string pdfPath, int fromPage, int toPage);
    void CopyPage(string pdfPath, int pageNumber, int insertAfterPage);
    void AddWhiteMargin(string pdfPath, int pageNumber, double marginSize, string direction, System.Windows.Media.Color color);
    void AddWhiteMarginToAll(string pdfPath, double marginSize, string direction, System.Windows.Media.Color color);
}
