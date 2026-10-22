public class ProbeSeal {
    public static void main(String[] a) throws Exception {
        byte[] der = java.nio.file.Files.readAllBytes(java.nio.file.Paths.get(a[0]));
        System.out.println("len=" + der.length);
        try { Object s = org.ofdrw.gm.ses.v4.SESeal.getInstance(der); System.out.println("v4=" + (s != null)); } catch (Throwable e) { System.out.println("v4-err=" + e.getClass().getSimpleName()); }
        try { Object s = org.ofdrw.gm.ses.v1.SESeal.getInstance(der); System.out.println("v1=" + (s != null)); } catch (Throwable e) { System.out.println("v1-err=" + e.getClass().getSimpleName()); }
    }
}