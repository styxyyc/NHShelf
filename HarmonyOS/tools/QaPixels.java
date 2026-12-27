// Decode the bundled test pages into transient RGBA buffers for the host OCR probe.
import java.io.*;
import java.util.zip.*;
import javax.imageio.ImageIO;
import java.awt.image.BufferedImage;
public class QaPixels {
  public static void main(String[] args) throws Exception {
    ImageIO.setUseCache(false);
    try (ZipFile book = new ZipFile("tests/reference/QA/Lettering-4.cbz")) {
      for (int n = 1; n <= 4; n++) {
        try (InputStream in = book.getInputStream(book.getEntry("0" + n + ".jpg"));
            DataOutputStream out = new DataOutputStream(new BufferedOutputStream(
              new FileOutputStream("test-output/plate" + n + ".rgba")))) {
          BufferedImage image = ImageIO.read(in);
          out.writeShort(image.getWidth());
          out.writeShort(image.getHeight());
          for (int y = 0; y < image.getHeight(); y++) for (int x = 0; x < image.getWidth(); x++) {
            out.writeInt((image.getRGB(x,y) << 8) | 255);
          }
        }
      }
    }
  }
}
