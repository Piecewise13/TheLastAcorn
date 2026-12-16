using System;
using UnityEngine;

public class StoryRails : MonoBehaviour
{
    [SerializeField] private GameObject barrier = null!;
    
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        barrier.SetActive(false);
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    public void OnTriggerEnter2D(Collider2D other)
    {
        barrier.SetActive(true);
    }
}
