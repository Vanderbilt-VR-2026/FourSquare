using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class TutorialCarousel : MonoBehaviour
{
    [Header("Tutorial Pages")]
    [SerializeField] private GameObject[] pages;

    [Header("Navigation")]
    [SerializeField] private Button previousButton;
    [SerializeField] private Button nextButton;
    [SerializeField] private TMP_Text pageIndicatorText;

    private int currentPage = 0;

    private void OnEnable()
    {
        previousButton.onClick.AddListener(PreviousPage);
        nextButton.onClick.AddListener(NextPage);

        currentPage = 0;
        ShowPage();
    }

    private void OnDisable()
    {
        previousButton.onClick.RemoveListener(PreviousPage);
        nextButton.onClick.RemoveListener(NextPage);
    }

    private void NextPage()
    {
        if (currentPage < pages.Length - 1)
        {
            currentPage++;
            ShowPage();
        }
    }

    private void PreviousPage()
    {
        if (currentPage > 0)
        {
            currentPage--;
            ShowPage();
        }
    }

    private void ShowPage()
    {
        if (pages == null || pages.Length == 0)
            return;

        for (int i = 0; i < pages.Length; i++)
        {
            if (pages[i] != null)
                pages[i].SetActive(i == currentPage);
        }

        pageIndicatorText.text =
            (currentPage + 1) + " / " + pages.Length;

        previousButton.interactable = currentPage > 0;
        nextButton.interactable =
            currentPage < pages.Length - 1;
    }
}